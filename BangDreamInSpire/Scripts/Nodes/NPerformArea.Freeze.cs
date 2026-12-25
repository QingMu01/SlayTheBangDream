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
    /// <summary>切换冻结表现；解冻时清空分组激活。</summary>
    public void SetFrozen(bool frozen)
    {
        if (_isFrozen == frozen) return;

        _isFrozen = frozen;
        if (!frozen)
        {
            _activatedGroups = PerformChord.None;
        }
        else if (_activationVfx != null && IsInstanceValid(_activationVfx.View))
        {
            _activationVfx.Clear();
        }

        RefreshFreezeLayout();
    }

    public void SetActivatedGroups(PerformChord groups)
    {
        if (_activatedGroups == groups) return;

        var newlyActivated = groups & ~_activatedGroups;
        _activatedGroups = groups;
        RefreshFreezeLayout(newlyActivated);
    }

    private void RefreshFreezeLayout(PerformChord newlyActivated = PerformChord.None)
    {
        // 布局补间的旧目标会在下一帧覆盖挂点。
        CancelSlotEntranceTween(true);
        CancelLayoutTween();
        _pendingEntranceSlots.Clear();
        _newlyActiveSlots.Clear();
        ApplyLayoutImmediately(newlyActivated);
    }

    private bool IsSlotHanging(int slotIndex)
    {
        if (!_isFrozen) return false;
        if (_activatedGroups == PerformChord.None || _scheme == null) return true;

        foreach (var group in _scheme.Groups)
        {
            if (slotIndex >= group.BaseSlotIndex && slotIndex < group.BaseSlotIndex + group.MaxSlots)
                return (_activatedGroups & group.Chord) == 0;
        }

        return true;
    }

    /// <summary>记录原始 modulate 供解冻恢复。</summary>
    private void CaptureSlotModulate(NPerformItem item)
    {
        _slotBaseModulate.TryAdd(item, item.Modulate);
    }

    private Color GetSlotBaseModulate(NPerformItem item)
    {
        CaptureSlotModulate(item);
        return _slotBaseModulate[item];
    }

    /// <summary>应用降亮并向内容模组提供冻结行布局。</summary>
    private void ApplyFrozenVisuals()
    {
        for (var index = 0; index < _items.Count; index++)
        {
            var item = _items[index];
            var original = GetSlotBaseModulate(item);
            item.Modulate = _isFrozen ? original * FrozenSlotTint : original;
        }

        if (!_isFrozen)
        {
            if (_freezeVfx != null && GodotObject.IsInstanceValid(_freezeVfx.View))
            {
                _freezeVfx.PlayHide();
                _retiringFreezeVfx = _freezeVfx;
            }

            _freezeVfx = null;
            return;
        }

        var groups = BuildFreezeGroups();
        if (groups.Count == 0 && _freezeVfx == null)
        {
            return;
        }

        if (_freezeVfx == null || !GodotObject.IsInstanceValid(_freezeVfx.View))
        {
            ReleaseRetiringFreezeVfx();
            _freezeVfx = PerformAreaVisuals.CreateFreezeVisual();
            if (_freezeVfx == null)
            {
                return;
            }

            _itemContainer?.AddChild(_freezeVfx.View);
            _freezeVfx.SetGroups(groups);
            _freezeVfx.PlayShow();
            return;
        }

        _freezeVfx.SetGroups(groups);
    }

    /// <summary>清掉仍在淡出的上一份冻结件。</summary>
    private void ReleaseRetiringFreezeVfx()
    {
        if (_retiringFreezeVfx == null)
            return;

        if (GodotObject.IsInstanceValid(_retiringFreezeVfx.View))
        {
            _retiringFreezeVfx.View.Hide();
            _retiringFreezeVfx.View.QueueFreeSafely();
        }
        _retiringFreezeVfx = null;
    }

    private List<PerformRowGroup> BuildFreezeGroups()
    {
        var groups = new List<PerformRowGroup>();
        if (_scheme == null || _itemContainer == null) return groups;

        foreach (var descriptor in _scheme.Groups)
        {
            if (!TryGetGroupRows(descriptor, out var rows, out var mirrored)) continue;
            groups.Add(new PerformRowGroup(descriptor.Chord, rows, mirrored)
            {
                Released = (_activatedGroups & descriptor.Chord) != 0
            });
        }

        return groups;
    }

    /// <summary>返回分组行范围、倾角与镜像信息。</summary>
    private bool TryGetGroupRows(PerformGroupDescriptor descriptor, out PerformRow[] rows, out bool mirrored)
    {
        rows = [];
        mirrored = IsMirroredCorner(GetCorner(descriptor.BaseSlotIndex));

        var collected = new List<PerformRow>(descriptor.MaxSlots);
        for (var local = 0; local < descriptor.MaxSlots; local++)
        {
            var slotIndex = descriptor.BaseSlotIndex + local;
            if (slotIndex < 1 || slotIndex > _items.Count) continue;

            var item = _items[slotIndex - 1];
            if (!item.Visible) continue;

            var scale = item.Scale;
            var size = new Vector2(
                Mathf.Abs(item.LocalSize.X * scale.X),
                Mathf.Abs(item.LocalSize.Y * scale.Y));
            if (size.X <= 0f || size.Y <= 0f) continue;

            // 槽位原点在靠近角色一侧的中点，右侧镜像由方案定义。
            var position = item.Position - new Vector2(mirrored ? 0f : size.X, size.Y * 0.5f);
            collected.Add(new PerformRow(new Rect2(position, size), item.HangTilt));
        }

        if (collected.Count == 0) return false;

        rows = collected.ToArray();
        return true;
    }

    private void ApplyActivatedGroupVisuals(PerformChord newlyActivated)
    {
        if (!_isFrozen || _activatedGroups == PerformChord.None || _scheme == null)
        {
            // 复活会在最后一次激活的同一帧清空掩码，已开始的收尾仍需播完。
            if (_activationVfx != null && IsInstanceValid(_activationVfx.View))
                _activationVfx.SetActive([]);
            return;
        }

        var visual = EnsureActivationVfx();
        if (visual == null) return;

        var states = new List<PerformActivationGroup>();
        var target = new Vector2(
            (GetHitboxLeftX() + GetHitboxRightX()) * 0.5f,
            (GetHitboxTopY() + GetHitboxBottomY()) * 0.5f);
        foreach (var descriptor in _scheme.Groups)
        {
            if ((_activatedGroups & descriptor.Chord) == 0) continue;
            if (!TryGetGroupRows(descriptor, out var rows, out var mirrored)) continue;

            var first = rows[0].Rect;
            var badge = new Vector2(mirrored ? first.End.X + 20f : first.Position.X - 20f, first.GetCenter().Y);
            states.Add(new PerformActivationGroup(descriptor.Chord, rows, badge, target, mirrored));
        }

        visual.SetActive(states);
        foreach (var state in states)
        {
            if ((newlyActivated & state.Group) != 0) visual.PlayOneShot(state);
        }
    }

    private IPerformAreaActivationVisual? EnsureActivationVfx()
    {
        if (_activationVfx != null && GodotObject.IsInstanceValid(_activationVfx.View))
        {
            return _activationVfx;
        }

        _activationVfx = PerformAreaVisuals.CreateActivationVisual();
        if (_activationVfx == null)
        {
            return null;
        }

        _itemContainer?.AddChild(_activationVfx.View);
        return _activationVfx;
    }
}
