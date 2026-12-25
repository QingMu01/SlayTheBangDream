using BangDreamInSpire.Scripts.Nodes.MegeScript;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;

namespace BangDreamInSpire.Scripts.Nodes;

public partial class BangDreamCharacterDetailsPopup
{
    private const float RelicTileHeight = 72f;

    private VBoxContainer? _relicsBox;
    private float _relicsAreaHeight = RelicTileHeight;

    private void RebuildRelics(IReadOnlyList<RelicModel> relics)
    {
        if (_relicsBox == null)
        {
            return;
        }

        ClearChildren(_relicsBox);

        if (relics.Count == 0)
        {
            _relicsBox.AddChild(BuildEmptyHint("该皮肤没有配置初始遗物"));
            _relicsAreaHeight = EmptyHintHeight;
            return;
        }

        // 少量遗物横向排列，更多时纵向列表。
        if (relics.Count <= 2)
        {
            var row = new HBoxContainer
            {
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            row.AddThemeConstantOverride("separation", 12);

            foreach (var relic in relics)
            {
                var tile = BuildRelicTile(relic);
                tile.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                row.AddChild(tile);
            }

            _relicsBox.AddChild(row);
            _relicsAreaHeight = RelicTileHeight;
            return;
        }

        foreach (var relic in relics)
        {
            _relicsBox.AddChild(BuildRelicRow(relic));
        }

        _relicsAreaHeight = relics.Count * 56f + (relics.Count - 1) * 10f;
    }

    /// <summary>创建横向遗物条目。</summary>
    private Control BuildRelicTile(RelicModel relic)
    {
        var tile = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0f, 64f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        tile.AddThemeConstantOverride("separation", 10);

        var icon = new TextureRect
        {
            Texture = relic.Icon,
            CustomMinimumSize = new Vector2(48f, 48f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspect,
            MouseFilter = MouseFilterEnum.Ignore
        };
        tile.AddChild(icon);

        var textBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        textBox.AddThemeConstantOverride("separation", 2);

        var title = new Label
        {
            Text = relic.Title.GetFormattedText(),
            MouseFilter = MouseFilterEnum.Ignore
        };
        title.AddThemeFontOverride("font", TitleFont);
        title.AddThemeFontSizeOverride("font_size", 14);
        title.AddThemeColorOverride("font_color", TextPrimary);
        textBox.AddChild(title);

        var description = new BangDreamRichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            AutoSizeEnabled = false,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            MaxFontSize = 12,
            MinFontSize = 10
        };
        description.AddThemeFontOverride("normal_font", NotoMedium);
        description.AddThemeFontSizeOverride("normal_font_size", 12);
        description.AddThemeColorOverride("default_color", TextMuted);
        description.Text = relic.DynamicDescription.GetFormattedText();
        textBox.AddChild(description);

        tile.AddChild(textBox);
        return tile;
    }

    private Control BuildRelicRow(RelicModel relic)
    {
        var row = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0f, 56f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddThemeConstantOverride("separation", 12);

        var icon = new TextureRect
        {
            Texture = relic.Icon,
            CustomMinimumSize = new Vector2(52f, 52f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspect,
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddChild(icon);

        var textBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        textBox.AddThemeConstantOverride("separation", 2);

        // 普通 Label 保留标题字体。
        var title = new Label
        {
            Text = relic.Title.GetFormattedText(),
            MouseFilter = MouseFilterEnum.Ignore
        };
        title.AddThemeFontOverride("font", TitleFont);
        title.AddThemeFontSizeOverride("font_size", 15);
        title.AddThemeColorOverride("font_color", TextPrimary);
        textBox.AddChild(title);

        var description = new BangDreamRichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            AutoSizeEnabled = false,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            MaxFontSize = 13,
            MinFontSize = 11
        };
        description.AddThemeFontOverride("normal_font", NotoMedium);
        description.AddThemeFontSizeOverride("normal_font_size", 13);
        description.AddThemeColorOverride("default_color", TextMuted);
        description.Text = relic.DynamicDescription.GetFormattedText();
        textBox.AddChild(description);

        row.AddChild(textBox);
        return row;
    }
}
