using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Extensions;
using BangDreamInSpire.Scripts.Interfaces.CardAugment;
using BangDreamInSpire.Scripts.Interfaces.CharacterAugment;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Mechanics.Perform;
using BangDreamInSpire.Scripts.Nodes.SubNode;
using BangDreamInSpire.Scripts.Nodes.VFX;
using BangDreamInSpire.Scripts.Utils;
using BangDreamInSpire.Scripts.Utils.Infos;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using STS2RitsuLib.Combat.SecondaryResources;

namespace BangDreamInSpire.Scripts.Nodes;

public partial class NPerformArea : Control, IPerformArea
{
    private async Task ApplySlotSync()
    {
        // 退树后不再为槽位创建补间。
        if (_isExiting || !IsInsideTree())
        {
            return;
        }

        EnsureSlotCount();

        if (_isFrozen)
        {
            RefreshFreezeLayout();
            return;
        }

        foreach (var slotIndex in _newlyActiveSlots)
        {
            if (slotIndex >= 1 && slotIndex <= _items.Count && !_pendingEntranceSlots.Contains(_items[slotIndex - 1]))
            {
                _pendingEntranceSlots.Add(_items[slotIndex - 1]);
            }
        }

        _newlyActiveSlots.Clear();
        ApplyItemVisibility();

        await AnimatePendingSlotEntrances();
        await AnimateLayout();
        SetHintTarget(GetHintAmount(), false, true);
    }

    private Task AnimateLayout()
    {
        if (_isExiting || !IsInsideTree()) return Task.CompletedTask;
        if (_itemContainer == null) return Task.CompletedTask;

        CancelSlotEntranceTween(true);
        CancelLayoutTween();
        var orderedSlotIndexes = _items.Count == 0
            ? []
            : Enumerable.Range(1, _items.Count).Where(_activeSlots.Contains).ToList();
        if (orderedSlotIndexes.Count == 0) return Task.CompletedTask;

        var tween = CreateTween();
        tween.SetParallel();
        tween.SetPauseMode(Tween.TweenPauseMode.Process);

        foreach (var slotIndex in orderedSlotIndexes)
        {
            var item = _items[slotIndex - 1];
            if (!item.IsInsideTree()) continue;

            tween.TweenProperty(item, "position", GetItemPosition(slotIndex), LayoutDuration)
                .SetTrans(Tween.TransitionType.Quad)
                .SetEase(Tween.EaseType.InOut);
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runningTween = new RunningTween(tween, completion);
        _layoutTween = runningTween;
        tween.Finished += () =>
        {
            completion.TrySetResult();
            if (_layoutTween == runningTween)
            {
                _layoutTween = null;
            }

            // 移动结束后重贴冻结层。
            if (_isFrozen) ApplyFrozenVisuals();
        };

        return completion.Task;
    }

    private void ApplyLayoutImmediately(PerformChord newlyActivated = PerformChord.None)
    {
        if (_itemContainer == null || _isApplyingLayout) return;

        // 冻结姿态直接应用，避免提线与槽位缓动脱节。
        _isApplyingLayout = true;
        try
        {
            ApplySlotPositions();
            ApplyItemVisibility(newlyActivated);
            UpdateHintPosition();
        }
        finally
        {
            _isApplyingLayout = false;
        }
    }

    private void ApplySlotPositions()
    {
        for (var slotIndex = 1; slotIndex <= _items.Count; slotIndex++)
        {
            if (!_activeSlots.Contains(slotIndex)) continue;

            var item = _items[slotIndex - 1];
            item.Position = GetItemPosition(slotIndex);
            item.SetHangTilt(IsSlotHanging(slotIndex) ? PerformHangStyle.TiltRadians(slotIndex) : 0f);
        }
    }

    /// <summary>刷新槽位显隐与视觉层；不得回调 ApplyLayoutImmediately 以免递归。</summary>
    private void ApplyItemVisibility(PerformChord newlyActivated = PerformChord.None)
    {
        for (var index = 0; index < _items.Count; index++)
        {
            _items[index].Visible = _activeSlots.Contains(index + 1);
        }

        ApplyFrozenVisuals();
        ApplyActivatedGroupVisuals(newlyActivated);
    }

    private void EnsureSlotCount()
    {
        if (_itemContainer == null) return;

        while (_items.Count < _slotCount)
        {
            var slotIndex = _items.Count + 1;
            var slot = NPerformItem.Create(this);
            slot.Position = GetItemPosition(slotIndex);
            ApplySlotScale(slot, slotIndex);
            // 新槽位先记录原始 modulate，供冻结恢复。
            CaptureSlotModulate(slot);
            _items.Add(slot);
            _itemContainer.AddChild(slot);
            if (_activeSlots.Contains(slotIndex))
            {
                _pendingEntranceSlots.Add(slot);
            }
        }

        while (_items.Count > _slotCount)
        {
            var slot = _items[^1];
            if (slot.Context != null)
            {
                slot.Context.Slot = null;
            }

            _items.RemoveAt(_items.Count - 1);
            _pendingEntranceSlots.Remove(slot);
            _slotBaseModulate.Remove(slot);
            slot.Visible = false;
            // 先解除模型引用再释放槽位。
            slot.Model = null;
            slot.QueueFree();
        }
    }

    private Task AnimatePendingSlotEntrances()
    {
        if (_itemContainer == null || _pendingEntranceSlots.Count == 0 || _isExiting)
        {
            return Task.CompletedTask;
        }

        CancelSlotEntranceTween(true);
        _enteringSlots.Clear();

        foreach (var slot in _pendingEntranceSlots.ToList())
        {
            var slotIndex = _items.IndexOf(slot) + 1;
            if (slotIndex < 1 || !slot.IsInsideTree()) continue;

            var targetPosition = GetItemPosition(slotIndex);
            var targetAlpha = slot.Modulate.A;
            _enteringSlots.Add(new SlotEntranceState(slot, targetPosition, targetAlpha));
            // 从命中框外侧滑入。
            var outward = IsMirroredCorner(GetCorner(slotIndex)) ? Vector2.Right : Vector2.Left;
            slot.Position = targetPosition + outward * SlotEntranceHorizontalOffset;
            SetItemAlpha(slot, 0f);
        }

        _pendingEntranceSlots.Clear();
        if (_enteringSlots.Count == 0) return Task.CompletedTask;

        var tween = CreateTween();
        tween.SetParallel();
        tween.SetPauseMode(Tween.TweenPauseMode.Process);

        for (var index = 0; index < _enteringSlots.Count; index++)
        {
            var state = _enteringSlots[index];
            var delay = index * SlotEntranceDelay;
            tween.TweenProperty(state.Slot, "position", state.TargetPosition, SlotEntranceDuration)
                .SetDelay(delay)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);
            tween.TweenProperty(state.Slot, "modulate:a", state.TargetAlpha, SlotEntranceDuration * 0.8f)
                .SetDelay(delay)
                .SetTrans(Tween.TransitionType.Quad)
                .SetEase(Tween.EaseType.Out);
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runningTween = new RunningTween(tween, completion);
        _slotEntranceTween = runningTween;
        tween.Finished += () =>
        {
            CompleteSlotEntrances();
            completion.TrySetResult();
            if (_slotEntranceTween == runningTween)
            {
                _slotEntranceTween = null;
            }
        };

        return completion.Task;
    }

    private static void SetItemAlpha(NPerformItem item, float alpha)
    {
        var modulate = item.Modulate;
        modulate.A = alpha;
        item.Modulate = modulate;
    }

    private void CompleteSlotEntrances()
    {
        foreach (var state in _enteringSlots)
        {
            if (!IsInstanceValid(state.Slot)) continue;
            state.Slot.Position = state.TargetPosition;
            SetItemAlpha(state.Slot, state.TargetAlpha);
        }

        _enteringSlots.Clear();
    }

    private void ApplyItemScale()
    {
        for (var index = 0; index < _items.Count; index++)
        {
            var item = _items[index];
            ApplySlotScale(item, index + 1);
            item.RefreshSlotColor();
        }
    }

    private void ReassignItemsToSlots()
    {
        var assignments = _items
            .Where(slot => slot is { Model: not null, Context: not null })
            .Select(slot => (slot.Model!, slot.Context!))
            .ToList();

        foreach (var slot in _items)
        {
            if (slot.Context != null)
            {
                slot.Context.Slot = null;
            }

            slot.Model = null;
            slot.Context = null;
        }

        foreach (var (cardModel, context) in assignments)
        {
            if (context.SlotIndex < 1 || context.SlotIndex > _items.Count)
            {
                context.Slot = null;
                continue;
            }

            var slot = _items[context.SlotIndex - 1];
            slot.Model = cardModel;
            slot.Context = context;
            context.Slot = slot;
        }
    }

    /// <summary>计算槽位原点。未镜像物品以右缘贴锚点，镜像物品以左缘贴锚点，
    /// 间距不随卡名宽度变化。</summary>
    private Vector2 GetItemPosition(int slotIndex)
    {
        if (_itemContainer == null) return Vector2.Zero;

        var anchor = _scheme?.GetSlotAnchor(slotIndex) ??
                     new PerformSlotAnchor(PerformSlotCorner.BottomCenter, slotIndex - 1);
        var stack = anchor.Offset * ItemSpacing * _itemScale;
        var approach = anchor.Offset * ItemApproachSpacing * _itemScale;
        var bottom = GetHitboxBottomY() - _itemContainer.Position.Y;

        var basePosition = anchor.Corner switch
        {
            PerformSlotCorner.TopLeft => new Vector2(
                GetHitboxLeftX() - SlotHitboxGap, GetHitboxTopY() + ItemHeight / 2f + stack),
            PerformSlotCorner.BottomLeft => new Vector2(
                GetHitboxLeftX() - SlotHitboxGap, bottom - ItemHeight / 2f - stack),
            PerformSlotCorner.TopRight => new Vector2(
                GetHitboxRightX() + SlotHitboxGap, GetHitboxTopY() + ItemHeight / 2f + stack),
            PerformSlotCorner.BottomRight => new Vector2(
                GetHitboxRightX() + SlotHitboxGap, bottom - ItemHeight / 2f - stack),
            _ => new Vector2(approach, bottom - ItemHeight / 2f - stack)
        };

        return IsSlotHanging(slotIndex)
            ? basePosition + PerformHangStyle.Offset(slotIndex, IsMirroredCorner(anchor.Corner))
            : basePosition;
    }

    private PerformSlotCorner GetCorner(int slotIndex)
    {
        return (_scheme?.GetSlotAnchor(slotIndex) ??
                new PerformSlotAnchor(PerformSlotCorner.BottomCenter, slotIndex - 1)).Corner;
    }

    /// <summary>右侧槽位水平镜像。</summary>
    private static bool IsMirroredCorner(PerformSlotCorner corner)
    {
        return corner is PerformSlotCorner.TopRight or PerformSlotCorner.BottomRight;
    }

    private void ApplySlotScale(NPerformItem item, int slotIndex)
    {
        item.ApplyLayoutScale(_itemScale, IsMirroredCorner(GetCorner(slotIndex)));
        item.SetHangTilt(IsSlotHanging(slotIndex) ? PerformHangStyle.TiltRadians(slotIndex) : 0f);
    }

    /// <summary>按演奏方案返回槽位颜色。</summary>
    internal Color GetSlotColor(NPerformItem item, CardModel? card)
    {
        var slotIndex = _items.IndexOf(item) + 1;
        return slotIndex >= 1 && _scheme != null
            ? _scheme.GetSlotColor(slotIndex, card)
            : PerformSlotColors.Default;
    }

    private float GetHitboxBottomY()
    {
        if (_studioPreviewHitbox is { } previewHitbox)
        {
            return previewHitbox.End.Y;
        }

        var creatureNode = _player?.Creature.GetCreatureNode();
        return creatureNode == null
            ? 0f
            : (GetGlobalTransform().AffineInverse() * creatureNode.GetBottomOfHitbox()).Y;
    }

    /// <summary>将命中框角点转换为容器局部坐标。</summary>
    private Vector2 ToContainerPoint(Vector2 hitboxGlobalPoint)
    {
        if (_itemContainer == null) return Vector2.Zero;
        return GetGlobalTransform().AffineInverse() * hitboxGlobalPoint - _itemContainer.Position;
    }

    private float GetHitboxLeftX()
    {
        if (_studioPreviewHitbox is { } previewHitbox)
        {
            return previewHitbox.Position.X;
        }

        var creatureNode = _player?.Creature.GetCreatureNode();
        return creatureNode == null ? 0f : ToContainerPoint(creatureNode.Hitbox.GlobalPosition).X;
    }

    private float GetHitboxRightX()
    {
        if (_studioPreviewHitbox is { } previewHitbox)
        {
            return previewHitbox.End.X;
        }

        var creatureNode = _player?.Creature.GetCreatureNode();
        return creatureNode == null
            ? 0f
            : ToContainerPoint(creatureNode.Hitbox.GlobalPosition + new Vector2(creatureNode.Hitbox.Size.X, 0f)).X;
    }

    private float GetHitboxTopY()
    {
        if (_studioPreviewHitbox is { } previewHitbox)
        {
            return previewHitbox.Position.Y;
        }

        var creatureNode = _player?.Creature.GetCreatureNode();
        return creatureNode == null ? 0f : ToContainerPoint(creatureNode.Hitbox.GlobalPosition).Y;
    }

    private void ApplyDeferredLayout()
    {
        if (_isExiting) return;

        ApplyLayoutImmediately();
        SetHintTarget(GetHintAmount(), true);
        if (_studioPreviewHitbox.HasValue)
        {
            _pendingEntranceSlots.Clear();
            _newlyActiveSlots.Clear();
            return;
        }
        TaskHelper.RunSafely(AnimatePendingSlotEntrances());
    }

    private void CancelLayoutTween()
    {
        if (_layoutTween == null) return;

        _layoutTween.Tween.Kill();
        _layoutTween.Completion.TrySetResult();
        _layoutTween = null;
    }

    private void CancelSlotEntranceTween(bool complete)
    {
        if (_slotEntranceTween != null)
        {
            _slotEntranceTween.Tween.Kill();
            _slotEntranceTween.Completion.TrySetResult();
            _slotEntranceTween = null;
        }

        if (complete)
        {
            CompleteSlotEntrances();
        }
        else
        {
            _enteringSlots.Clear();
            _pendingEntranceSlots.Clear();
        }
    }
}
