using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Extensions;
using BangDreamInSpire.Scripts.Interfaces.CharacterAugment;
using BangDreamInSpire.Scripts.Nodes.MegeScript;
using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Cards;
using STS2RitsuLib;
using STS2RitsuLib.Scaffolding.Characters;

namespace BangDreamInSpire.Scripts.Nodes;

/// <summary>展示角色皮肤、初始卡组与遗物。</summary>
public partial class BangDreamCharacterDetailsPopup : Control
{
    [Signal]
    public delegate void SkinChangedEventHandler(string skinPath);

    private static readonly Color TextPrimary = new(0.086f, 0.125f, 0.18f);
    private static readonly Color TextMuted = new(0.42f, 0.46f, 0.52f);
    private static readonly Color ScrimColor = new(0.03f, 0.05f, 0.09f, 0.34f);

    private static readonly FontVariation? NotoBold =
        ResourceLoader.Load<FontVariation>("res://themes/fonts/jpn/noto_sans_cjkjp_bold_shared.tres");

    private static readonly FontVariation? NotoMedium =
        ResourceLoader.Load<FontVariation>("res://themes/fonts/jpn/noto_sans_cjkjp_medium_shared.tres");

    // 标题字体与正文区分。
    private static readonly FontVariation? TitleFont =
        ResourceLoader.Load<FontVariation>("res://themes/fonts/zhs/source_han_serif_sc_bold_shared.tres");

    private const float PanelOpenScale = 0.96f;

    // 面板高度取左右栏内容最大值并居中。
    private const float PanelContentTop = 112f;
    private const float SectionLabelHeight = 24f;
    private const float SectionGap = 8f;
    private const float PanelBottomPadding = 36f;
    private const float SkinColumnTop = 166f;
    private const float SkinColumnFallbackHeight = 280f;
    private const float PanelMinHeight = 420f;
    private const float PanelMaxHeight = 720f;
    private const float EmptyHintHeight = 20f;

    private ColorRect? _scrim;
    private Panel? _panel;
    private ColorRect? _topAccent;
    private ColorRect? _divider;
    private TextureRect? _emblem;
    private Label? _title;
    private Label? _roman;
    private Button? _closeButton;
    private Label? _skinLabel;
    private Color _accentColor = Colors.White;
    private Label? _cardsLabel;
    private Label? _relicsLabel;
    private BangDreamSkinSelector? _skinSelector;

    private Tween? _tween;
    private CharacterModel? _character;
    private bool _suppressSkinRefresh;

    public bool IsOpen => Visible;

    public override void _EnterTree()
    {
        BangDreamTools.ConfigureMegaText(GetNodeOrNull<Control>("%ClassLabel"), maxFontSize: 15, minFontSize: 9);
    }

    public override void _Ready()
    {
        _scrim = GetNode<ColorRect>("%Scrim");
        _panel = GetNode<Panel>("%Panel");
        _topAccent = GetNode<ColorRect>("%TopAccent");
        _divider = GetNode<ColorRect>("%Divider");
        _emblem = GetNode<TextureRect>("%Emblem");
        _title = GetNode<Label>("%Title");
        _roman = GetNode<Label>("%Roman");
        _closeButton = GetNode<Button>("%CloseButton");
        _skinLabel = GetNode<Label>("%SkinLabel");
        _cardsLabel = GetNode<Label>("%CardsLabel");
        _relicsLabel = GetNode<Label>("%RelicsLabel");
        _skinSelector = GetNode<BangDreamSkinSelector>("%SkinSelector");
        _cardsRow = GetNode<VBoxContainer>("%CardsRow");
        _relicsBox = GetNode<VBoxContainer>("%RelicsBox");

        _scrim.GuiInput += OnScrimGuiInput;
        _closeButton.Pressed += Close;
        _skinSelector.Connect(BangDreamSkinSelector.SignalName.SkinSelected,
            Callable.From((Action<string>)OnSkinSelected));

        Visible = false;
        _panel.Modulate = new Color(1f, 1f, 1f, 0f);
    }

    /// <summary>刷新角色数据，支持关闭状态下更新。</summary>
    public void SetCharacter(CharacterModel character, StartRunLobby? lobby)
    {
        _character = character;

        var group = character is IGroupableCharacter groupable ? groupable.Group : (CharacterGroup?)null;
        var bandColor = group?.GetGroupInfo().Color ?? Colors.White;
        var accentColor = bandColor.ToAccentColor();
        var memberColor = character.NameColor;

        ApplyPalette(accentColor, memberColor);

        if (_title != null)
        {
            _title.Text = new LocString("characters", character.CharacterSelectTitle).GetFormattedText();
        }

        if (character is IBangDreamMateData mateData)
        {
            if (_roman != null)
            {
                _roman.Text = mateData.MemberNameRoman.ToUpperInvariant();
            }
        }

        ApplyEmblem(character);
        AlignHeader();

        var skinSupportCharacter = character as ISkinSupportCharacter;
        var hasSkins = skinSupportCharacter != null;

        if (_skinSelector != null)
        {
            _skinSelector.Visible = hasSkins;
        }

        if (_skinLabel != null)
        {
            _skinLabel.Visible = hasSkins;
        }

        if (hasSkins && _skinSelector != null)
        {
            _suppressSkinRefresh = true;
            _skinSelector.Init(skinSupportCharacter!, lobby);
            _suppressSkinRefresh = false;
        }

        RefreshContent();
    }

    /// <summary>优先使用角色图标，缺省回退乐队 Logo。</summary>
    private void ApplyEmblem(CharacterModel character)
    {
        if (_emblem == null)
        {
            return;
        }

        ClearChildren(_emblem);
        _emblem.Texture = null;

        var iconPath = (character as IModCharacterAssetOverrides)?.CustomIconPath;
        if (!string.IsNullOrWhiteSpace(iconPath) && ResourceLoader.Exists(iconPath)
                                                 && ResourceLoader.Load<PackedScene>(iconPath) is { } iconScene)
        {
            _emblem.AddChild(iconScene.Instantiate());
            _emblem.Modulate = Colors.White;
            _emblem.Visible = true;
            return;
        }

        if (character is IBangDreamMateData mateData)
        {
            _emblem.Texture = BangDreamCharacterSelector.LoadTexture(mateData.SelectLogo);
        }

        _emblem.Visible = _emblem.Texture != null;
    }

    /// <summary>对齐标题并按班级文字调整胶囊宽度。</summary>
    private void AlignHeader()
    {
        if (_title == null)
        {
            return;
        }

        if (_roman != null)
        {
            _roman.Position = new Vector2(_title.Position.X, _roman.Position.Y);
        }
    }

    public void Open()
    {
        if (Visible)
        {
            return;
        }

        Visible = true;
        _tween?.Kill();

        if (_scrim != null)
        {
            _scrim.Color = new Color(ScrimColor.R, ScrimColor.G, ScrimColor.B, 0f);
        }

        if (_panel != null)
        {
            _panel.PivotOffset = _panel.Size * 0.5f;
            _panel.Scale = new Vector2(PanelOpenScale, PanelOpenScale);
            _panel.Modulate = new Color(1f, 1f, 1f, 0f);
        }

        _tween = CreateTween();
        _tween.SetParallel()
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        if (_scrim != null)
        {
            _tween.TweenProperty(_scrim, "color:a", ScrimColor.A, 0.18f);
        }

        if (_panel != null)
        {
            _tween.TweenProperty(_panel, "modulate:a", 1f, 0.18f);
            _tween.TweenProperty(_panel, "scale", Vector2.One, 0.22f);
        }
    }

    public void Close()
    {
        if (!Visible)
        {
            return;
        }

        _tween?.Kill();
        ResetCardHover();
        if (_panel != null)
        {
            _panel.PivotOffset = _panel.Size * 0.5f;
        }

        _tween = CreateTween();
        _tween.SetParallel()
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.In);
        if (_scrim != null)
        {
            _tween.TweenProperty(_scrim, "color:a", 0f, 0.14f);
        }

        if (_panel != null)
        {
            _tween.TweenProperty(_panel, "modulate:a", 0f, 0.14f);
            _tween.TweenProperty(_panel, "scale", new Vector2(0.97f, 0.97f), 0.14f);
        }

        _tween.Chain().TweenCallback(Callable.From(() => Visible = false));
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !@event.IsActionPressed("ui_cancel"))
        {
            return;
        }

        Close();
        GetViewport().SetInputAsHandled();
    }

    private void OnScrimGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    private void OnSkinSelected(string skinPath)
    {
        if (_suppressSkinRefresh)
        {
            return;
        }

        EmitSignal(SignalName.SkinChanged, skinPath);
        RefreshContent();
    }

    private void ApplyPalette(Color accentColor, Color memberColor)
    {
        _accentColor = accentColor;

        if (_topAccent != null)
        {
            _topAccent.Color = accentColor;
        }

        if (_divider != null)
        {
            _divider.Color = new Color(accentColor.R, accentColor.G, accentColor.B, 0.35f);
        }

        foreach (var label in new[] { _skinLabel, _cardsLabel, _relicsLabel })
        {
            label?.AddThemeColorOverride("font_color", accentColor);
        }

        if (_emblem != null)
        {
            _emblem.Modulate = new Color(memberColor.R, memberColor.G, memberColor.B, 0.95f);
        }
    }

    private void RefreshContent()
    {
        if (_character == null)
        {
            return;
        }

        var skinPath = _skinSelector?.CurrentSkinPath;
        var skinInfo = string.IsNullOrWhiteSpace(skinPath) ? null : SkinManager.GetSkinInfo(skinPath);

        var deck = skinInfo != null
            ? skinInfo.GetStartingDeck().ToList()
            : _character.StartingDeck.ToList();
        IEnumerable<RelicModel> relicSource = skinInfo != null
            ? skinInfo.GetStartingRelics()
            : _character.StartingRelics;
        // 隐藏遗物不展示。
        var relics = relicSource.Where(RitsuLibFramework.IsRelicVisible).ToList();
        var extraDeck = skinInfo?.GetStartingExtraDeck().ToList() ?? [];

        RebuildCards(deck, extraDeck);
        RebuildRelics(relics);
        FitPanelHeight();
    }

    /// <summary>按左右栏内容调整高度并居中。</summary>
    private void FitPanelHeight()
    {
        if (_panel == null)
        {
            return;
        }

        var cardsContentBottom = PanelContentTop + SectionLabelHeight + SectionGap + _cardsAreaHeight;
        var relicsContentBottom = cardsContentBottom + SectionGap + SectionLabelHeight + SectionGap + _relicsAreaHeight;

        // 左栏高度取皮肤选择器最小高度。
        var skinSelectorHeight = _skinSelector?.GetChildOrNull<Control>(0)?.GetCombinedMinimumSize().Y
            ?? SkinColumnFallbackHeight;
        var skinContentBottom = SkinColumnTop + skinSelectorHeight;

        var height = Mathf.Clamp(
            Mathf.Max(relicsContentBottom, skinContentBottom) + PanelBottomPadding,
            PanelMinHeight,
            PanelMaxHeight);

        var parentHeight = (_panel.GetParent() as Control)?.Size.Y ?? 0f;
        var top = parentHeight > 0f ? Mathf.Max(8f, (parentHeight - height) * 0.5f) : _panel.Position.Y;
        _panel.Position = new Vector2(_panel.Position.X, top);
        _panel.Size = new Vector2(_panel.Size.X, height);

        // 面板尺寸同步给纸纹着色器。
        if (_panel.GetNodeOrNull<ColorRect>("%PaperGrain")?.Material is ShaderMaterial paperMaterial)
        {
            paperMaterial.SetShaderParameter("area_size", _panel.Size);
        }
    }

    private static Control BuildEmptyHint(string text)
    {
        var label = new BangDreamLabel
        {
            Text = text,
            MouseFilter = MouseFilterEnum.Ignore,
            MaxFontSize = 13,
            MinFontSize = 11
        };
        label.AddThemeFontOverride("font", NotoMedium);
        label.AddThemeFontSizeOverride("font_size", 13);
        label.AddThemeColorOverride("font_color", TextMuted);
        return label;
    }

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFreeSafely();
        }
    }
}
