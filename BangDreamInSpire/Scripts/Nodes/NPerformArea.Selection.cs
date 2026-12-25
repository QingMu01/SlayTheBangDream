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
    public bool IsSlotSelectionActive => _slotSelectionCard != null;

    public CardModel? SlotSelectionCard => _slotSelectionCard;

    public int HoveredSlotIndex => _slotSelectionHoveredSlot;

    /// <summary>进入手动落位选择并高亮候选槽位。</summary>
    public void BeginSlotSelection(
        CardModel cardModel,
        PerformSlotSelectionMode mode,
        IReadOnlyList<PerformSlotCandidate> candidates)
    {
        // 防止 BeginDrag 与 TargetSelection 重复提示。
        if (_slotSelectionCard == cardModel && _slotSelectionMode == mode &&
            _slotSelectionCandidates.SequenceEqual(candidates))
        {
            RefreshSlotSelection();
            return;
        }

        EndSlotSelection();
        if (mode == PerformSlotSelectionMode.None || candidates.Count == 0) return;

        _slotSelectionCard = cardModel;
        _slotSelectionMode = mode;
        _slotSelectionCandidates.AddRange(candidates);
        SetProcess(true);
        UpdateSlotSelection(force: true);
        ShowSelectionPrompt();
    }

    /// <summary>立即按鼠标位置刷新指向。</summary>
    public void RefreshSlotSelection()
    {
        if (_slotSelectionCard == null) return;

        UpdateSlotSelection(force: true);
    }

    /// <summary>返回当前落位结果并结束选择。</summary>
    public PerformEnqueueRequest TryConsumeSlotSelection()
    {
        var request = BuildSelectedRequest();
        EndSlotSelection();
        return request;
    }

    public void EndSlotSelection()
    {
        _slotSelectionCard = null;
        _slotSelectionMode = PerformSlotSelectionMode.None;
        _slotSelectionCandidates.Clear();
        _slotSelectionHoveredSlot = 0;
        _slotSelectionPointerSlot = 0;
        SetProcess(false);
        ResetSlotSelectionVisuals();
        HideSelectionPrompt();
        PerformTargetingArrow.End();
    }

    public override void _Process(double delta)
    {
        if (_slotSelectionCard == null) return;

        UpdateSlotSelection(force: false);
        UpdateSelectionPromptPosition();
    }

    /// <summary>刷新候选指向；force 用于立即建立高亮。</summary>
    private void UpdateSlotSelection(bool force)
    {
        RefreshHoveredSlot(force);
    }

    /// <summary>记录 Godot 鼠标拾取，手算命中仅作兜底。</summary>
    internal void NotifySlotPointerEntered(NPerformItem item)
    {
        if (_slotSelectionCard == null) return;

        var slotIndex = _items.IndexOf(item) + 1;
        if (!IsCandidateSlot(slotIndex)) return;

        _slotSelectionPointerSlot = slotIndex;
        RefreshHoveredSlot(force: true);
    }

    internal void NotifySlotPointerExited(NPerformItem item)
    {
        if (_slotSelectionCard == null) return;
        if (_items.IndexOf(item) + 1 != _slotSelectionPointerSlot) return;

        _slotSelectionPointerSlot = 0;
        RefreshHoveredSlot(force: true);
    }

    /// <summary>依次使用鼠标拾取、手算命中与视口坐标判定。</summary>
    private void RefreshHoveredSlot(bool force = false)
    {
        var hovered = _slotSelectionPointerSlot;
        if (hovered <= 0)
        {
            hovered = HitTestCandidateSlot(GetGlobalMousePosition());
        }

        if (hovered <= 0)
        {
            // 坐标空间不一致时用视口坐标兜底。
            var viewportMouse = GetViewport().GetMousePosition();
            if (!viewportMouse.IsEqualApprox(GetGlobalMousePosition()))
            {
                hovered = HitTestCandidateSlot(viewportMouse);
            }
        }

        if (!force && hovered == _slotSelectionHoveredSlot) return;

        _slotSelectionHoveredSlot = hovered;
        ApplySlotSelectionVisuals();

        // 指向候选槽位时高亮原版箭头。
        PerformTargetingArrow.SetHighlighted(hovered > 0);
    }

    private bool IsCandidateSlot(int slotIndex)
    {
        return slotIndex >= 1 &&
               _slotSelectionCandidates.Any(candidate => candidate.SlotIndex == slotIndex);
    }

    public string DescribeSlotSelection()
    {
        var mouse = GetGlobalMousePosition();
        var geometry = _slotSelectionCandidates
            .Where(candidate => candidate.SlotIndex >= 1 && candidate.SlotIndex <= _items.Count)
            .Select(candidate =>
            {
                var item = _items[candidate.SlotIndex - 1];
                item.TryHitTest(mouse, SlotSelectionHitPadding, out var center, out var halfSize);
                var scale = item.GetGlobalTransform().X.Length();
                return $"#{candidate.SlotIndex} origin={item.GlobalPosition} center={center} half={halfSize} " +
                       $"scale={scale:0.###}";
            });

        return $"pointerSlot={_slotSelectionPointerSlot} hoveredSlot={_slotSelectionHoveredSlot} " +
               $"manualSlot={HitTestCandidateSlot(mouse)} mouseCanvas={mouse} " +
               $"mouseViewport={GetViewport().GetMousePosition()} area={GlobalPosition} " +
               $"[{string.Join("; ", geometry)}]";
    }

    /// <summary>后绘制槽位优先，忽略未激活槽位。</summary>
    private int HitTestCandidateSlot(Vector2 globalPoint)
    {
        for (var index = _slotSelectionCandidates.Count - 1; index >= 0; index--)
        {
            var slotIndex = _slotSelectionCandidates[index].SlotIndex;
            if (slotIndex < 1 || slotIndex > _items.Count) continue;

            var item = _items[slotIndex - 1];
            if (item.TryHitTest(globalPoint, SlotSelectionHitPadding)) return slotIndex;
        }

        return 0;
    }

    private PerformEnqueueRequest BuildSelectedRequest()
    {
        if (_slotSelectionHoveredSlot <= 0) return default;
        if (_slotSelectionMode == PerformSlotSelectionMode.Slot)
        {
            return PerformEnqueueRequest.Slot(_slotSelectionHoveredSlot);
        }

        var candidate = _slotSelectionCandidates
            .FirstOrDefault(candidate => candidate.SlotIndex == _slotSelectionHoveredSlot);
        return PerformEnqueueRequest.ForGroup(candidate.Group);
    }

    /// <summary>刷新候选高亮，分组模式同时高亮同组候选。</summary>
    private void ApplySlotSelectionVisuals()
    {
        var highlightsGroup = _slotSelectionMode == PerformSlotSelectionMode.Group && _slotSelectionHoveredSlot > 0;
        var hoveredCandidate = highlightsGroup
            ? _slotSelectionCandidates.FirstOrDefault(candidate => candidate.SlotIndex == _slotSelectionHoveredSlot)
            : default;

        foreach (var candidate in _slotSelectionCandidates)
        {
            if (candidate.SlotIndex < 1 || candidate.SlotIndex > _items.Count) continue;

            var isHovered = _slotSelectionHoveredSlot > 0 &&
                            (candidate.SlotIndex == _slotSelectionHoveredSlot ||
                             highlightsGroup && candidate.Group == hoveredCandidate.Group);
            _items[candidate.SlotIndex - 1].SetSelectionState(isHovered
                ? PerformSlotSelectionState.Hovered
                : PerformSlotSelectionState.Candidate);
        }

        UpdateSelectionPromptText();
    }

    private void ShowSelectionPrompt()
    {
        if (_selectionPrompt == null) return;

        _selectionPromptTween?.Kill();
        _selectionPrompt.Visible = true;
        UpdateSelectionPromptPosition();
        _selectionPromptTween = CreateTween();
        _selectionPromptTween.SetParallel();
        _selectionPromptTween.TweenProperty(_selectionPrompt, "modulate:a", 1f, 0.16f).From(0f);
        _selectionPromptTween.TweenProperty(_selectionPrompt, "scale", Vector2.One, 0.2f)
            .From(Vector2.One * 0.94f)
            .SetTrans(Tween.TransitionType.Back)
            .SetEase(Tween.EaseType.Out);
    }

    private void HideSelectionPrompt()
    {
        _selectionPromptTween?.Kill();
        _selectionPromptTween = null;
        if (_selectionPrompt != null) _selectionPrompt.Visible = false;
    }

    private void UpdateSelectionPromptText()
    {
        if (_selectionTitle == null || _selectionDetail == null) return;

        const string prefix = "BANG_DREAM_IN_SPIRE_PERFORM_TARGET_";
        var isGroup = _slotSelectionMode == PerformSlotSelectionMode.Group;
        _selectionTitle.Text = new LocString("gameplay_ui", prefix + (isGroup ? "GROUP" : "SLOT"))
            .GetFormattedText();

        var detailKey = "AIM";
        if (_slotSelectionHoveredSlot > 0)
        {
            detailKey = isGroup ? "GROUP_READY" :
                _items[_slotSelectionHoveredSlot - 1].Model == null ? "SLOT_READY" : "REPLACE_READY";
        }

        var detail = new LocString("gameplay_ui", prefix + detailKey);
        detail.Add("Slot", _slotSelectionHoveredSlot);
        _selectionDetail.Text = detail.GetFormattedText();
    }

    /// <summary>在候选槽位上方显示不镜像的操作提示。</summary>
    private void UpdateSelectionPromptPosition()
    {
        if (_selectionPrompt == null) return;

        var inverse = GetGlobalTransform().AffineInverse();
        Rect2? bounds = null;
        foreach (var candidate in _slotSelectionCandidates)
        {
            if (candidate.SlotIndex < 1 || candidate.SlotIndex > _items.Count) continue;
            var item = _items[candidate.SlotIndex - 1];
            if (!item.TryHitTest(item.GetSlotGlobalCenter(), 0f, out var center, out var halfSize)) continue;

            var rect = new Rect2(inverse * (center - halfSize), Vector2.Zero)
                .Expand(inverse * (center + halfSize));
            bounds = bounds?.Merge(rect) ?? rect;
        }

        if (bounds == null) return;
        _selectionPrompt.Size = _selectionPrompt.GetCombinedMinimumSize();
        _selectionPrompt.PivotOffset = _selectionPrompt.Size / 2f;
        var position = new Vector2(
            bounds.Value.GetCenter().X - _selectionPrompt.Size.X / 2f,
            bounds.Value.Position.Y - _selectionPrompt.Size.Y - 18f);

        // 屏幕边缘也须完整显示提示。
        var viewport = GetViewport().GetVisibleRect().Grow(-12f);
        var canvasInverse = GetGlobalTransformWithCanvas().AffineInverse();
        var visible = new Rect2(canvasInverse * viewport.Position, Vector2.Zero)
            .Expand(canvasInverse * viewport.End);
        position.X = Mathf.Clamp(position.X, visible.Position.X,
            Mathf.Max(visible.Position.X, visible.End.X - _selectionPrompt.Size.X));
        position.Y = Mathf.Clamp(position.Y, visible.Position.Y,
            Mathf.Max(visible.Position.Y, visible.End.Y - _selectionPrompt.Size.Y));
        _selectionPrompt.Position = position;
    }

    private void ResetSlotSelectionVisuals()
    {
        foreach (var item in _items)
        {
            item.SetSelectionState(PerformSlotSelectionState.None);
        }
    }
}
