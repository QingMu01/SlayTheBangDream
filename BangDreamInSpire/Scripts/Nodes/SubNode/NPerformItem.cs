using BangDreamInSpire.Scripts.Interfaces.CardAugment;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Mechanics.Perform;
using BangDreamInSpire.Scripts.Utils;
using BangDreamInSpire.Scripts.Utils.Infos;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace BangDreamInSpire.Scripts.Nodes.SubNode;

public enum PerformSlotSelectionState
{
    None,

    Candidate,

    /// <summary>当前指向，分组模式同组高亮。</summary>
    Hovered
}

public partial class NPerformItem : NClickableControl, IPerformSlot
{
    private static readonly StringName RectSizeShaderParameter = "rect_size";
    private static readonly StringName RevealProgressShaderParameter = "reveal_progress";
    private static readonly StringName DotColorShaderParameter = "dot_color";

    private static readonly Color DefaultColor = PerformSlotColors.Default;
    private static Texture2D? _externalDefaultPortrait;
    private static bool _externalDefaultPortraitLoaded;

    private const float HintHighlightExtension = 15f;
    private const float HintHighlightDuration = 0.18f;
    private const float CardEnterBounceDistance = 14f;
    private const float CardEnterPushDuration = 0.06f;
    private const float CardEnterReturnDuration = 0.14f;
    private const float PortraitRevealDuration = IPerformSlot.DefaultPortraitRevealDuration;
    private const float MinimumItemWidth = 160f;
    private const float ItemHeight = 50f;
    private const float BackgroundWidthExtension = 5f;
    private const float TitleHorizontalPadding = 48f;

    /// <summary>标题相对卡面相片的内缩。</summary>
    private const float TitleInsetHorizontal = 24f;
    private const float TitleInsetVertical = 4f;
    private const float PortraitSweepAlpha = 0.75f;
    private const float SelectionCandidateLighten = 0.25f;
    private const float SelectionHoveredLighten = 0.6f;

    private NCard? _card;
    private NPerformArea? _parent;
    private CardModel? _cardModel;

    private ColorRect? _background;
    private Control? _cardContainer;
    private TextureRect? _cardPortrait;
    private ColorRect? _cardOverlay;
    private ColorRect? _portraitSweepLight;
    private ColorRect? _selectionOutline;
    private Control? _holder;
    private Control? _titleHolder;
    private Label? _cardTitle;

    private Vector2 _backgroundSize;
    private Vector2 _backgroundTopRight;
    private float _backgroundBaseWidth;
    private Vector2 _itemSize = new(MinimumItemWidth, ItemHeight);
    private bool _isAdjustingBackgroundRect;
    private bool _isHintHighlighted;
    private PerformSlotSelectionState _selectionState = PerformSlotSelectionState.None;
    private bool _isCardEnterBouncePending;
    private bool _isPortraitRevealPending;
    private bool _isWaitingForCardArrival;
    private bool _suppressPortraitSweep;
    private bool _isMirrored;
    private float _portraitRevealProgress = 1f;
    private Vector2 _cardContainerBasePosition;

    private Tween? _fadeInTween;
    private Tween? _fadeOutTween;
    private Tween? _hintHighlightTween;
    private Tween? _cardEnterTween;
    private Tween? _hangTween;
    private Tween? _portraitRevealTween;
    private Tween? _selectionTween;

    public CardModel? Model
    {
        get => _cardModel;
        set
        {
            if (_cardModel == value) return;

            _cardModel = value;
            _suppressPortraitSweep = value is IPerformCard { IsInstant: true };
            _fadeInTween?.Kill();
            _fadeOutTween?.Kill();
            _fadeInTween = null;
            _fadeOutTween = null;
            _card?.QueueFreeSafely();
            _card = null;
            if (value == null)
            {
                _portraitRevealTween?.Kill();
                _portraitRevealTween = null;
                _isPortraitRevealPending = false;
                _isWaitingForCardArrival = false;
                SetPortraitRevealProgress(1f);
            }

            RefreshVisuals();
            if (value != null && !_isWaitingForCardArrival)
            {
                PlayPortraitReveal();
            }
        }
    }

    public PerformContext? Context { get; set; }

    /// <summary>未缩放槽位尺寸，宽度随卡名调整。</summary>
    public Vector2 LocalSize => _itemSize;

    public bool IsArrivalVisualPlaying => _isWaitingForCardArrival || _isPortraitRevealPending ||
                                          _isCardEnterBouncePending ||
                                          (_portraitRevealTween?.IsRunning() ?? false) ||
                                          (_cardEnterTween?.IsRunning() ?? false);

    public static NPerformItem Create(NPerformArea parent, CardModel? model = null)
    {
        var item = PreloadKey.PerformItem.GetScene().Instantiate<NPerformItem>();
        item._parent = parent;

        item.Model = model;
        item.Modulate = parent.Modulate;

        return item;
    }

    public override void _Ready()
    {
        _holder = GetNode<Control>("%Holder");
        _holder.Rotation = HangTilt;
        _background = GetNode<ColorRect>("%Background");
        _cardContainer = GetNode<Control>("Holder/MarginContainer");
        _cardPortrait = GetNode<TextureRect>("%Portrait");
        _cardOverlay = GetNode<ColorRect>("%Overlay");
        _portraitSweepLight = GetNode<ColorRect>("%SweepLight");
        _titleHolder = GetNode<Control>("%TitleHolder");
        _cardTitle = GetNode<Label>("%Title");
        _selectionOutline = GetNode<ColorRect>("%SelectionOutline");

        _backgroundSize = _background.Size;
        _backgroundTopRight = GetTopRight(_background);
        _backgroundBaseWidth = _background.Size.X;
        _cardContainerBasePosition = _cardContainer.Position;
        _background.ItemRectChanged += OnBackgroundRectChanged;
        _cardPortrait.Resized += UpdatePortraitShaderSize;
        _cardOverlay.Resized += UpdateOverlayShaderSize;
        _portraitSweepLight.Resized += UpdatePortraitSweepShaderSize;
        _cardTitle.Resized += ApplyTitleMirror;

        UpdateBackgroundShaderSize();
        UpdatePortraitShaderSize();
        UpdateOverlayShaderSize();
        UpdatePortraitSweepShaderSize();
        RefreshVisuals();
        ApplyTitleMirror();
        SetPortraitRevealProgress(_portraitRevealProgress);
        ApplyHintHighlightImmediately();
        UpdateSelectionOutline();
        ConnectSignals();
        MouseEntered += OnPointerEntered;
        MouseExited += OnPointerExited;

        if (_isPortraitRevealPending)
        {
            PlayPortraitReveal();
        }

        if (_isCardEnterBouncePending)
        {
            PlayCardEnterBounce();
        }
    }

    public override void _ExitTree()
    {
        MouseEntered -= OnPointerEntered;
        MouseExited -= OnPointerExited;

        if (_background != null) _background.ItemRectChanged -= OnBackgroundRectChanged;
        if (_cardPortrait != null) _cardPortrait.Resized -= UpdatePortraitShaderSize;
        if (_cardOverlay != null) _cardOverlay.Resized -= UpdateOverlayShaderSize;
        if (_portraitSweepLight != null) _portraitSweepLight.Resized -= UpdatePortraitSweepShaderSize;
        if (_cardTitle != null) _cardTitle.Resized -= ApplyTitleMirror;

        Model = null;
        Context = null;

        _fadeInTween?.Kill();
        _fadeOutTween?.Kill();
        _hintHighlightTween?.Kill();
        _cardEnterTween?.Kill();
        _hangTween?.Kill();
        _portraitRevealTween?.Kill();

        _selectionTween?.Kill();

        _card?.QueueFreeSafely();
        _card = null;
    }

    public Vector2 GetSlotGlobalCenter()
    {
        if (_cardContainer == null) return GlobalPosition;

        return GetGlobalTransform() * GetContainerLocalCenter();
    }

    /// <summary>卡片容器中心的槽位局部坐标。</summary>
    private Vector2 GetContainerLocalCenter()
    {
        // 同帧读取前强制更新 Container 尺寸。
        return _cardContainerBasePosition + _itemSize / 2f;
    }

    /// <summary>绑定所属演奏区，场景内置实例在就绪后补绑。</summary>
    internal void AttachToArea(NPerformArea area)
    {
        _parent = area;
    }

    /// <summary>设置选择高亮，与余音提示独立叠加。</summary>
    public void SetSelectionState(PerformSlotSelectionState state)
    {
        if (_selectionState == state) return;

        _selectionState = state;
        ApplySlotColor();
        UpdateSelectionOutline();
    }

    /// <summary>候选呼吸描边，指向稳定加亮。</summary>
    private void UpdateSelectionOutline()
    {
        if (_selectionOutline == null) return;

        _selectionTween?.Kill();
        _selectionTween = null;
        var wasVisible = _selectionOutline.Visible;
        _selectionOutline.Visible = _selectionState != PerformSlotSelectionState.None;
        if (!_selectionOutline.Visible) return;

        var hovered = _selectionState == PerformSlotSelectionState.Hovered ? 1f : 0f;
        if (!_selectionOutline.IsInsideTree()) return;

        _selectionTween = CreateTween();
        _selectionTween.SetParallel();
        var fadeIn = _selectionTween.TweenProperty(_selectionOutline, "modulate:a", 1f, 0.16f);
        if (!wasVisible) fadeIn.From(0f);

        _selectionTween.TweenMethod(
            Callable.From<float>(value => _selectionOutline.SetInstanceShaderParameter("hovered", value)),
            _selectionOutline.GetInstanceShaderParameter("hovered").AsSingle(), hovered, 0.12f);
    }

    /// <summary>按卡片容器全局中心与缩放尺寸命中测试，兼容零尺寸根节点和镜像。</summary>
    public bool TryHitTest(Vector2 globalPoint, float padding = 0f)
    {
        return TryHitTest(globalPoint, padding, out _, out _);
    }

    /// <summary>命中测试并返回使用的中心与半尺寸。</summary>
    public bool TryHitTest(Vector2 globalPoint, float padding, out Vector2 center, out Vector2 halfSize)
    {
        var transform = GetGlobalTransform();
        center = _cardContainer == null ? transform.Origin : transform * GetContainerLocalCenter();

        // 半尺寸按全局基向量计算，包含父级缩放。
        var localHalf = _cardContainer == null
            ? Vector2.Zero
            : _cardContainer.Size * 0.5f + Vector2.One * padding;
        halfSize = new Vector2(localHalf.X * transform.X.Length(), localHalf.Y * transform.Y.Length());

        if (_cardContainer == null || !IsVisibleInTree()) return false;

        var delta = globalPoint - center;
        return Mathf.Abs(delta.X) <= halfSize.X && Mathf.Abs(delta.Y) <= halfSize.Y;
    }

    private void OnPointerEntered()
    {
        _parent?.NotifySlotPointerEntered(this);
    }

    private void OnPointerExited()
    {
        _parent?.NotifySlotPointerExited(this);
    }

    /// <summary>应用槽位缩放与水平镜像。</summary>
    public void ApplyLayoutScale(float itemScale, bool mirrored)
    {
        _isMirrored = mirrored;
        Scale = new Vector2(mirrored ? -itemScale : itemScale, itemScale);
        ApplyTitleMirror();
    }

    /// <summary>再次翻转标题以保持正读。</summary>
    private void ApplyTitleMirror()
    {
        if (_cardTitle == null) return;

        _cardTitle.Scale = _isMirrored ? new Vector2(-1f, 1f) : Vector2.One;
        _cardTitle.PivotOffset = _isMirrored ? _cardTitle.Size / 2f : Vector2.Zero;
    }

    public void PlayCardEnterBounce()
    {
        PlayPortraitReveal();
        _isCardEnterBouncePending = _cardContainer == null;
        if (_cardContainer == null) return;

        _cardEnterTween?.Kill();
        _cardContainer.Position = _cardContainerBasePosition;

        _cardEnterTween = CreateTween();
        _cardEnterTween.SetPauseMode(Tween.TweenPauseMode.Process);
        _cardEnterTween.TweenProperty(_cardContainer, "position",
                _cardContainerBasePosition + Vector2.Right * CardEnterBounceDistance, CardEnterPushDuration)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);
        _cardEnterTween.TweenProperty(_cardContainer, "position", _cardContainerBasePosition,
                CardEnterReturnDuration)
            .SetTrans(Tween.TransitionType.Back)
            .SetEase(Tween.EaseType.Out);

        var runningTween = _cardEnterTween;
        _cardEnterTween.Finished += () =>
        {
            if (_cardEnterTween == runningTween)
            {
                _cardEnterTween = null;
            }
        };
    }

    public void PrepareCardArrival()
    {
        _portraitRevealTween?.Kill();
        _portraitRevealTween = null;
        _isPortraitRevealPending = false;
        _isWaitingForCardArrival = true;
        _suppressPortraitSweep = false;
        SetPortraitRevealProgress(0f);
    }

    /// <summary>跳过与演奏反馈重复的入场扫光。</summary>
    public void SuppressPortraitSweep()
    {
        _suppressPortraitSweep = true;
        if (_portraitSweepLight != null) _portraitSweepLight.Visible = false;
    }

    public void PlayPortraitReveal(float duration = PortraitRevealDuration)
    {
        _portraitRevealTween?.Kill();
        _portraitRevealTween = null;
        _isWaitingForCardArrival = false;
        SetPortraitRevealProgress(0f);

        if (_cardPortrait == null)
        {
            _isPortraitRevealPending = true;
            return;
        }

        _isPortraitRevealPending = false;
        if (duration <= 0f)
        {
            SetPortraitRevealProgress(1f);
            return;
        }

        _portraitRevealTween = CreateTween();
        _portraitRevealTween.SetPauseMode(Tween.TweenPauseMode.Process);
        _portraitRevealTween.TweenMethod(
                Callable.From<double>(progress => SetPortraitRevealProgress((float)progress)),
                0d,
                1d,
                duration)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);

        var runningTween = _portraitRevealTween;
        _portraitRevealTween.Finished += () =>
        {
            SetPortraitRevealProgress(1f);
            if (_portraitRevealTween == runningTween)
            {
                _portraitRevealTween = null;
            }
        };
    }

    private void SetPortraitRevealProgress(float progress)
    {
        _portraitRevealProgress = Math.Clamp(progress, 0f, 1f);
        _cardPortrait?.SetInstanceShaderParameter(RevealProgressShaderParameter, _portraitRevealProgress);
        _cardOverlay?.SetInstanceShaderParameter(RevealProgressShaderParameter, _portraitRevealProgress);
        _portraitSweepLight?.SetInstanceShaderParameter(RevealProgressShaderParameter, _portraitRevealProgress);
        if (_portraitSweepLight != null) _portraitSweepLight.Visible = !_suppressPortraitSweep;
    }

    public void SetHintHighlighted(bool highlighted, bool immediately = false)
    {
        if (_isHintHighlighted == highlighted && !immediately) return;

        _isHintHighlighted = highlighted;
        _hintHighlightTween?.Kill();
        _hintHighlightTween = null;
        if (_background == null) return;

        var targetWidth = _backgroundBaseWidth + (highlighted ? HintHighlightExtension : 0f);
        if (immediately)
        {
            SetBackgroundWidth(targetWidth);
            return;
        }

        _hintHighlightTween = CreateTween();
        _hintHighlightTween.SetPauseMode(Tween.TweenPauseMode.Process);
        _hintHighlightTween.TweenProperty(_background, "size:x", targetWidth, HintHighlightDuration)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(highlighted ? Tween.EaseType.Out : Tween.EaseType.InOut);
        _hintHighlightTween.Finished += () => _hintHighlightTween = null;
    }

    private void ApplyHintHighlightImmediately()
    {
        SetBackgroundWidth(_backgroundBaseWidth + (_isHintHighlighted ? HintHighlightExtension : 0f));
    }

    private void SetBackgroundWidth(float width)
    {
        if (_background == null) return;

        var size = _background.Size;
        size.X = width;
        _background.Size = size;
    }

    private static Vector2 GetTopRight(Control control)
    {
        return control.Position + Vector2.Right * control.Size.X;
    }

    private void OnBackgroundRectChanged()
    {
        if (_background == null || _isAdjustingBackgroundRect) return;

        if (!_background.Size.IsEqualApprox(_backgroundSize))
        {
            _isAdjustingBackgroundRect = true;
            _background.Position = _backgroundTopRight - Vector2.Right * _background.Size.X;
            _isAdjustingBackgroundRect = false;
        }

        _backgroundSize = _background.Size;
        _backgroundTopRight = GetTopRight(_background);
        UpdateBackgroundShaderSize();
    }

    private void UpdateBackgroundShaderSize()
    {
        _background?.SetInstanceShaderParameter(RectSizeShaderParameter, _background.Size);
    }

    private void UpdatePortraitShaderSize()
    {
        _cardPortrait?.SetInstanceShaderParameter(RectSizeShaderParameter, _cardPortrait.Size);
    }

    private void UpdateOverlayShaderSize()
    {
        _cardOverlay?.SetInstanceShaderParameter(RectSizeShaderParameter, _cardOverlay.Size);
    }

    private void UpdatePortraitSweepShaderSize()
    {
        _portraitSweepLight?.SetInstanceShaderParameter(RectSizeShaderParameter, _portraitSweepLight.Size);
    }

    private void RefreshVisuals()
    {
        if (_cardPortrait != null)
        {
            if (Model?.Portrait is { } portrait)
            {
                _cardPortrait.Texture = portrait;
            }
            else
            {
                const string defaultPortraitPath = "res://BangDreamInSpire/images/sceneui/default_portrait.png";
                _cardPortrait.Texture = GetDefaultPortrait(defaultPortraitPath);
            }
        }

        if (_cardTitle != null)
        {
            _cardTitle.Text = Model?.Title ?? string.Empty;
        }

        UpdateAdaptiveWidth();
        ApplySlotColor();
    }

    private static Texture2D? GetDefaultPortrait(string projectPath)
    {
        if (ResourceLoader.Exists(projectPath))
        {
            return BangDreamPreloadManager.GetTexture2D(projectPath);
        }

        if (_externalDefaultPortraitLoaded)
        {
            return _externalDefaultPortrait;
        }

        _externalDefaultPortraitLoaded = true;
        var externalPath = ProjectSettings.GlobalizePath(
            "res://../BangDreamInSpire/BangDreamInSpire/images/sceneui/default_portrait.png");
        if (!Godot.FileAccess.FileExists(externalPath))
        {
            return null;
        }

        var image = new Image();
        var result = image.LoadPngFromBuffer(Godot.FileAccess.GetFileAsBytes(externalPath));
        if (result != Error.Ok)
        {
            image.Dispose();
            return null;
        }

        _externalDefaultPortrait = ImageTexture.CreateFromImage(image);
        image.Dispose();
        return _externalDefaultPortrait;
    }

    /// <summary>按演奏方案重新取色。</summary>
    public void RefreshSlotColor()
    {
        ApplySlotColor();
    }

#if TOOLS
    internal void SetStudioCard(string title, Texture2D? portrait)
    {
        if (_cardTitle == null || _cardPortrait == null) return;
        _cardTitle.Text = title;
        if (portrait != null) _cardPortrait.Texture = portrait;
        UpdateAdaptiveWidth();
    }
#endif

    private void ApplySlotColor()
    {
        if (_background == null) return;

        // 选择高亮叠加在方案配色上。
        _background.Modulate = ApplySelectionTint(_parent?.GetSlotColor(this, Model) ?? DefaultColor);

        var dotColor = _background.Modulate;
        dotColor.A = 0.3f;
        _cardOverlay?.SetInstanceShaderParameter(DotColorShaderParameter, dotColor);

        if (_portraitSweepLight != null)
        {
            var sweepColor = _background.Modulate.Lightened(0.45f);
            sweepColor.A = PortraitSweepAlpha;
            _portraitSweepLight.Color = sweepColor;
        }
    }

    private Color ApplySelectionTint(Color color)
    {
        return _selectionState switch
        {
            PerformSlotSelectionState.Hovered => color.Lightened(SelectionHoveredLighten),
            PerformSlotSelectionState.Candidate => color.Lightened(SelectionCandidateLighten),
            _ => color
        };
    }

    private void UpdateAdaptiveWidth()
    {
        if (_background == null || _cardContainer == null || _cardPortrait == null || _cardOverlay == null ||
            _cardTitle == null)
            return;

        var titleWidth = _cardTitle.GetThemeFont("font")
            .GetStringSize(
                _cardTitle.Text,
                HorizontalAlignment.Left,
                -1f,
                _cardTitle.GetThemeFontSize("font_size"))
            .X;
        var itemWidth = Mathf.Ceil(Mathf.Max(MinimumItemWidth, titleWidth + TitleHorizontalPadding));
        var itemSize = new Vector2(itemWidth, ItemHeight);
        _itemSize = itemSize;

        _cardPortrait.CustomMinimumSize = itemSize;
        _cardOverlay.CustomMinimumSize = itemSize;
        _cardContainer.CustomMinimumSize = itemSize;
        _cardContainer.Size = itemSize;
        _cardContainer.Position = new Vector2(-itemWidth, -ItemHeight / 2f);
        _cardContainerBasePosition = _cardContainer.Position;

        if (_selectionOutline != null)
        {
            _selectionOutline.Position = _cardContainerBasePosition;
            _selectionOutline.Size = itemSize;
            _selectionOutline.SetInstanceShaderParameter(RectSizeShaderParameter, itemSize);
        }

        UpdateTitleHolderSize(itemWidth);
        UpdateHangPivot();

        _backgroundBaseWidth = itemWidth + BackgroundWidthExtension;
        _background.CustomMinimumSize = new Vector2(_backgroundBaseWidth, _background.Size.Y);
        SetBackgroundWidth(_backgroundBaseWidth + (_isHintHighlighted ? HintHighlightExtension : 0f));

        UpdateBackgroundShaderSize();
        UpdatePortraitShaderSize();
        UpdateOverlayShaderSize();
        UpdatePortraitSweepShaderSize();
    }

    /// <summary>冻结悬挂倾角。</summary>
    public float HangTilt { get; private set; }

    /// <summary>提线需要提前拿到目标倾角，实际歌单在线头靠近时才倾斜。</summary>
    public void SetHangTilt(float radians, bool immediately = false)
    {
        if (!immediately && HangTilt == radians) return;
        HangTilt = radians;
        if (_holder == null) return;

        _hangTween?.Kill();
        if (immediately || !IsVisibleInTree())
        {
            _holder.Rotation = radians;
            return;
        }

        _hangTween = CreateTween();
        _hangTween.TweenProperty(_holder, "rotation", radians, 0.14f)
            .SetDelay(radians == 0f ? 0f : 0.14f)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);
    }

    /// <summary>支点为 Holder 本地坐标的外上角。</summary>
    private void UpdateHangPivot()
    {
        if (_holder == null) return;
        _holder.PivotOffset = new Vector2(-_itemSize.X, -_itemSize.Y * 0.5f);
    }

    /// <summary>标题放在普通 Control 下，避免 Container 重置反向翻转。</summary>
    private void UpdateTitleHolderSize(float itemWidth)
    {
        if (_titleHolder == null) return;

        _titleHolder.Position = new Vector2(
            -itemWidth + TitleInsetHorizontal, -ItemHeight / 2f + TitleInsetVertical);
        _titleHolder.Size = new Vector2(
            itemWidth - TitleInsetHorizontal * 2f, ItemHeight - TitleInsetVertical * 2f);
    }

    protected override void OnFocus()
    {
        if (Model == null) return;

        _card ??= NCard.Create(Model);

        if (_card != null && _parent != null)
        {
            if (_card.GetParent() != _parent)
            {
                _parent.AddChildSafely(_card);
            }

            _card.UpdateVisuals(PileType.Hand, CardPreviewMode.Normal);
            _card.Scale = Vector2.Zero;
            _card.GlobalPosition = GetViewport().GetVisibleRect().GetCenter();

            _fadeOutTween?.Kill();
            _fadeInTween?.Kill();
            _fadeInTween = CreateTween();
            _fadeInTween.TweenProperty(_card, "scale", Vector2.One, 0.2f);
        }
    }

    protected override void OnUnfocus()
    {
        // 捕获当前卡，避免 tween 完成后读到替换实例。
        var card = _card;
        if (!card.IsValid()) return;

        _fadeInTween?.Kill();
        _fadeOutTween?.Kill();
        _fadeOutTween = CreateTween();
        _fadeOutTween.TweenProperty(card, "scale", Vector2.Zero, 0.2f);
        _fadeOutTween.Finished += () => { _parent?.RemoveChildSafely(card); };
    }
}
