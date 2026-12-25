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
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using STS2RitsuLib.Combat.SecondaryResources;

namespace BangDreamInSpire.Scripts.Nodes;

/// <summary>按角色演奏方案管理歌单槽位、布局与交互表现。</summary>
public partial class NPerformArea
{
    private const float ItemHeight = 64f;
    private const float ItemSpacing = 70f;
    private const float ItemApproachSpacing = 25f;

    private const float SlotHitboxGap = 10f;

    private const float LayoutDuration = 0.25f;
    private const float SlotEntranceDuration = 0.3f;
    private const float SlotEntranceDelay = 0.04f;
    private const float SlotEntranceHorizontalOffset = 56f;
    private const float HintFadeDuration = 0.12f;
    private const float HintVerticalOffset = 5f;

    private static readonly Color FrozenSlotTint = new(0.67f, 0.67f, 0.76f);

    private const float SlotSelectionHitPadding = 8f;

    private float _itemScale = 0.7f;

    [Export(PropertyHint.Range, "0.1,2.0,0.01")]
    public float ItemScale
    {
        get => _itemScale;
        set
        {
            _itemScale = Math.Max(0.1f, value);
            ApplyItemScale();
        }
    }

    private Control? _itemContainer;
    private TextureRect? _hint;
    private PanelContainer? _selectionPrompt;
    private Label? _selectionTitle;
    private Label? _selectionDetail;
    private Tween? _selectionPromptTween;
    private Player? _player;
    private IPerformScheme? _scheme;
    private Rect2? _studioPreviewHitbox;

    private readonly List<NPerformItem> _items = [];
    private readonly List<NPerformItem> _pendingEntranceSlots = [];
    private readonly List<SlotEntranceState> _enteringSlots = [];
    private readonly HashSet<int> _activeSlots = [];
    private readonly List<int> _newlyActiveSlots = [];
    private readonly Dictionary<CardModel, (Transform2D Transform, Vector2 Size)> _lastCardSlotLayouts = [];
    private readonly HashSet<CardModel> _pendingArrivalBounces = [];
    private readonly List<PerformSlotCandidate> _slotSelectionCandidates = [];

    private RunningTween? _layoutTween;
    private RunningTween? _slotEntranceTween;
    private RunningTween? _hintTween;
    private int _slotCount;
    private int _displayedHintAmount;
    private int _targetHintAmount;
    private NPerformItem? _hintHighlightedSlot;
    private float _hintPositionX;
    private bool _isHintInitialized;
    private bool _isHintAnimating;
    private bool _hintNeedsPositionRefresh;
    private bool _isExiting;
    private bool _isApplyingLayout;
    private bool _subscribedToResourceChanged;

    // 核心只计算布局；冻结与激活表现由内容模组通过 PerformAreaVisuals 注册。
    private IPerformAreaFreezeVisual? _freezeVfx;

    /// <summary>正在淡出的上一份冻结件：解冻淡出期间再冻结时必须先清掉它，否则两层会叠在一起。</summary>
    private IPerformAreaFreezeVisual? _retiringFreezeVfx;
    private IPerformAreaActivationVisual? _activationVfx;
    private bool _isFrozen;
    private PerformChord _activatedGroups = PerformChord.None;
    private readonly Dictionary<NPerformItem, Color> _slotBaseModulate = [];

    private CardModel? _slotSelectionCard;
    private PerformSlotSelectionMode _slotSelectionMode = PerformSlotSelectionMode.None;
    private int _slotSelectionHoveredSlot;
    private int _slotSelectionPointerSlot;

    private sealed record RunningTween(Tween Tween, TaskCompletionSource Completion);

    private sealed record SlotEntranceState(NPerformItem Slot, Vector2 TargetPosition, float TargetAlpha);

    public static NPerformArea Create(Player? player)
    {
        var area = PreloadKey.PerformArea.GetScene().Instantiate<NPerformArea>();
        area._player = player;
        if (player != null && !LocalContext.IsMe(player))
        {
            area.Modulate = new Color(0.5f, 0.5f, 0.5f);
        }

        return area;
    }

    /// <summary>绑定演奏方案，必须在 SyncSlots 前调用。</summary>
    public void SubmitScheme(IPerformScheme scheme)
    {
        _scheme = scheme;
    }

#if TOOLS
    internal void ConfigureStudioPreview(Rect2 hitbox) => _studioPreviewHitbox = hitbox;

    internal NPerformItem GetStudioSlot(int slotIndex) => _items[slotIndex - 1];

    internal void ResetStudioPreview()
    {
        SetFrozen(false);
        ReleaseRetiringFreezeVfx();
        _activationVfx?.Clear();
        foreach (var item in _items) item.SetHangTilt(0f, immediately: true);
    }
#endif

    public override void _Ready()
    {
        _itemContainer = GetNode<Control>("%ItemContainer");
        if (_studioPreviewHitbox.HasValue) _itemContainer.Position = Vector2.Zero;
        _hint = GetNode<TextureRect>("%Hint");
        _selectionPrompt = GetNode<PanelContainer>("%SelectionPrompt");
        _selectionTitle = GetNode<Label>("%SelectionTitle");
        _selectionDetail = GetNode<Label>("%SelectionDetail");
        _hintPositionX = _hint.Position.X;
        _items.AddRange(_itemContainer.GetChildren().OfType<NPerformItem>());
        foreach (var item in _items)
        {
            item.AttachToArea(this);
            CaptureSlotModulate(item);
        }

        Visible = _slotCount > 0;
        EnsureSlotCount();
        ApplyItemScale();
        ApplyLayoutImmediately();
        SetProcess(false);
        SetHintTarget(GetHintAmount(), true);
        Callable.From(ApplyDeferredLayout).CallDeferred();
    }

    public void SubmitChanged()
    {
        if (_player == null)
        {
            throw new InvalidOperationException("player is null.");
        }

        if (_scheme is not { UsesSlotHint: true })
        {
            return;
        }

        // 重连或复活时避免重复订阅。
        if (_subscribedToResourceChanged)
        {
            return;
        }

        SecondaryResourceStateStore.Get(_player).Changed += OnSecondaryResourceChanged;
        _subscribedToResourceChanged = true;
    }

    public override void _ExitTree()
    {
        _isExiting = true;
        _slotSelectionCard = null;
        _slotSelectionMode = PerformSlotSelectionMode.None;
        _slotSelectionCandidates.Clear();
        _slotSelectionHoveredSlot = 0;
        _slotSelectionPointerSlot = 0;
        SetProcess(false);
        HideSelectionPrompt();
        PerformTargetingArrow.End();

        if (_subscribedToResourceChanged && _player != null &&
            SecondaryResourceStateStore.TryGet(_player, out var resourceState))
        {
            resourceState.Changed -= OnSecondaryResourceChanged;
        }

        _subscribedToResourceChanged = false;

        CancelLayoutTween();
        CancelSlotEntranceTween(false);
        CancelHintTween();
        SetHintHighlightedSlot(null, true);
        _lastCardSlotLayouts.Clear();
        _pendingArrivalBounces.Clear();
    }

    /// <summary>同步槽位总数、激活集合与布局。</summary>
    public void SyncSlots(int totalSlotCount, IReadOnlyCollection<int> activeSlots)
    {
        var nextSlotCount = Math.Max(0, totalSlotCount);
        var nextActiveSlots = activeSlots.ToHashSet();
        var changed = _slotCount != nextSlotCount || !_activeSlots.SetEquals(nextActiveSlots);

        _slotCount = nextSlotCount;
        Visible = _slotCount > 0 && nextActiveSlots.Count > 0;

        ApplyItemScale();

        if (!changed) return;

        foreach (var slotIndex in nextActiveSlots.Where(slotIndex => !_activeSlots.Contains(slotIndex)))
        {
            _newlyActiveSlots.Add(slotIndex);
        }

        _activeSlots.Clear();
        _activeSlots.UnionWith(nextActiveSlots);

        TaskHelper.RunSafely(ApplySlotSync());
    }

    public void AddItem(CardModel cardModel, PerformContext context, bool waitForCardArrival)
    {
        if (_itemContainer == null || _items.Any(item => item.Model == cardModel)) return;
        if (context.SlotIndex < 1 || context.SlotIndex > _items.Count) return;

        var slot = _items[context.SlotIndex - 1];
        if (slot.Model != null) return;

        var cardArrivalAlreadyFinished = _pendingArrivalBounces.Remove(cardModel);
        if (waitForCardArrival || cardArrivalAlreadyFinished)
        {
            slot.PrepareCardArrival();
        }

        slot.Model = cardModel;
        slot.Context = context;
        context.Slot = slot;
        if (_isFrozen) ApplyFrozenVisuals();
        CacheCardSlotLayout(cardModel, slot);
        if (cardArrivalAlreadyFinished)
        {
            slot.PlayCardEnterBounce();
        }
    }

    public void PlayCardArrivalBounce(CardModel cardModel)
    {
        var slot = _items.FirstOrDefault(item => item.Model == cardModel);
        if (slot != null)
        {
            slot.PlayCardEnterBounce();
        }
        else if (cardModel.Pile?.Type == BangDreamConst.PerformPile)
        {
            _pendingArrivalBounces.Add(cardModel);
        }
    }

    public void RemoveItem(CardModel cardModel)
    {
        var item = _items.FirstOrDefault(candidate => candidate.Model == cardModel);
        _pendingArrivalBounces.Remove(cardModel);
        if (item == null) return;

        CacheCardSlotLayout(cardModel, item);

        if (item.Context != null)
        {
            item.Context.Slot = null;
        }

        item.Context = null;
        item.Model = null;
        if (_isFrozen) ApplyFrozenVisuals();
    }

    public bool TryGetCardSlotCenter(CardModel cardModel, out Vector2 center)
    {
        return TryGetCardSlotLayout(cardModel, out center, out _);
    }

    /// <summary>返回槽位中心与未缩放尺寸；移除后沿用最后布局。</summary>
    public bool TryGetCardSlotLayout(CardModel cardModel, out Vector2 center, out Vector2 size)
    {
        var found = TryGetCardSlotTransform(cardModel, out var transform, out size);
        center = transform.Origin;
        return found;
    }

    public bool IsSlotLayoutPlaying => (_layoutTween?.Tween.IsRunning() ?? false) ||
                                       (_slotEntranceTween?.Tween.IsRunning() ?? false);

    /// <inheritdoc />
    public Transform2D GlobalTransform => GetGlobalTransform();

    /// <inheritdoc />
    public Task AwaitProcessFrame() => NodeUtil.AwaitProcessFrame(this);

    /// <inheritdoc />
    public void AddVfx(Node vfx) => this.AddChildSafely(vfx);

    private const string PerformFlashVfxPath = "res://BangDreamInSpire/scenes/vfx/perform_flash_vfx.tscn";

    /// <inheritdoc />
    public void PlayFlashVfx(CardModel card)
    {
        if (!IsInsideTree()) return;

        // 身印与槽位几何无关，放在槽位布局判定之前。
        PerformBodyVfxRegistry.TryPlay(card);

        if (!TryGetCardSlotTransform(card, out var slotTransform, out var slotSize)) return;

        var slot = _items.FirstOrDefault(item => item.Model == card);
        if (slot != null)
        {
            slot.SuppressPortraitSweep();
        }

        var relativeTransform = GlobalTransform.AffineInverse() * slotTransform;
        if (TryPlaySlotVfx(card, slotSize, relativeTransform))
        {
            return;
        }

        var vfx = BangDreamPreloadManager.GetScene(PerformFlashVfxPath).Instantiate<PerformFlashVfx>();
        vfx.FlashColor = slot != null ? GetSlotColor(slot, card) : PerformSlotColors.Default;
        vfx.ConfigureSlot(slotSize, relativeTransform);
        AddVfx(vfx);
    }

    /// <summary>
    /// 牌声明了登记键时走专属演奏反馈；键未登记、场景缺失或根节点不实现
    /// <see cref="IPerformSlotVfx" /> 时回落通用扫光。
    /// </summary>
    private bool TryPlaySlotVfx(CardModel card, Vector2 slotSize, Transform2D relativeTransform)
    {
        if (card is not IPerformSlotVfxCard slotVfxCard) return false;
        if (!PerformSlotVfxRegistry.TryResolve(slotVfxCard.PerformSlotVfxKey, out var scenePath)) return false;
        if (!ResourceLoader.Exists(scenePath)) return false;

        var vfxRoot = BangDreamPreloadManager.GetScene(scenePath).Instantiate();
        if (vfxRoot is not IPerformSlotVfx slotVfx)
        {
            BangDreamInSpireCore.Logger.Warn(
                $"演奏反馈场景 {scenePath} 的根节点未实现 IPerformSlotVfx，已回落通用扫光。");
            vfxRoot.QueueFreeSafely();
            return false;
        }

        slotVfx.ConfigureSlot(slotSize, relativeTransform);
        AddVfx(vfxRoot);
        return true;
    }

    /// <summary>返回保留父级缩放与镜像的槽位中心变换。</summary>
    public bool TryGetCardSlotTransform(CardModel cardModel, out Transform2D transform, out Vector2 size)
    {
        transform = Transform2D.Identity;
        size = Vector2.Zero;
        var activeSlot = _items.FirstOrDefault(item => item.Model == cardModel);
        if (activeSlot != null)
        {
            (transform, size) = CacheCardSlotLayout(cardModel, activeSlot);
            return true;
        }

        if (_player == cardModel.Owner)
        {
            var slotIndex = _player.AttachedData().PerformManager.GetExpectedSlotIndex(cardModel);
            if (slotIndex >= 1 && slotIndex <= _items.Count && _activeSlots.Contains(slotIndex))
            {
                var slot = _items[slotIndex - 1];
                (transform, size) = CacheCardSlotLayout(cardModel, slot);
                return true;
            }
        }

        if (!_lastCardSlotLayouts.TryGetValue(cardModel, out var layout)) return false;

        (transform, size) = layout;
        return true;
    }

    private (Transform2D Transform, Vector2 Size) CacheCardSlotLayout(CardModel cardModel, NPerformItem slot)
    {
        var transform = slot.GetGlobalTransform();
        transform.Origin = slot.GetSlotGlobalCenter();
        var layout = (transform, slot.LocalSize);
        _lastCardSlotLayouts[cardModel] = layout;
        return layout;
    }

    /// <summary>批量调整后平滑重排现有槽位。</summary>
    public void RefreshItemLayout()
    {
        ReassignItemsToSlots();
        if (_isFrozen)
        {
            RefreshFreezeLayout();
            return;
        }

        ApplyItemVisibility();
        TaskHelper.RunSafely(AnimateLayout());
    }

}
