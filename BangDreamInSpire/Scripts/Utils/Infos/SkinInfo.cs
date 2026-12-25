using System.Collections.Concurrent;
using BangDreamInSpire.Scripts.Extensions;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace BangDreamInSpire.Scripts.Utils.Infos;

public class SkinInfo
{
    private static readonly Dictionary<Type, Func<string, AbstractModel?>> ModelFactories = new()
    {
        [typeof(CardModel)] = BangDreamModelHelper.GetCardModelByEntry,
        [typeof(RelicModel)] = BangDreamModelHelper.GetRelicModelByEntry,
        [typeof(PotionModel)] = BangDreamModelHelper.GetPotionModelByEntry
    };

    /// <summary>皮肤中所有资源路径槽位；校验与预载共用同一份清单。</summary>
    private static readonly (string Field, Func<SkinTemplate, string?> Read)[] VisualPathSlots =
    [
        (nameof(MultiplayerVisual.VisualScene), t => t.MultiplayerVisual.VisualScene),
        (nameof(MultiplayerVisual.RestSiteScene), t => t.MultiplayerVisual.RestSiteScene),
        (nameof(MultiplayerVisual.MerchantScene), t => t.MultiplayerVisual.MerchantScene),
        (nameof(MultiplayerVisual.ArmPointingTexture), t => t.MultiplayerVisual.ArmPointingTexture),
        (nameof(MultiplayerVisual.ArmRockTexture), t => t.MultiplayerVisual.ArmRockTexture),
        (nameof(MultiplayerVisual.ArmPaperTexture), t => t.MultiplayerVisual.ArmPaperTexture),
        (nameof(MultiplayerVisual.ArmScissorsTexture), t => t.MultiplayerVisual.ArmScissorsTexture),
        (nameof(MultiplayerVfx.MusicNote), t => t.MultiplayerVfx.MusicNote),
        (nameof(Ui.EnergyCounterScene), t => t.Ui.EnergyCounterScene),
        (nameof(Ui.MapMarker), t => t.Ui.MapMarker),
        (nameof(Ui.MusicCardFrame), t => t.Ui.MusicCardFrame),
        (nameof(Ui.TopBarGoldIcon), t => t.Ui.TopBarGoldIcon),
        (nameof(Ui.TopBarHpIcon), t => t.Ui.TopBarHpIcon),
        (nameof(Ui.TopBarFloorIcon), t => t.Ui.TopBarFloorIcon),
        (nameof(Ui.TopBarAscensionIcon), t => t.Ui.TopBarAscensionIcon),
        (nameof(Ui.TopBarMapIcon), t => t.Ui.TopBarMapIcon),
        (nameof(Ui.TopBarDeckIcon), t => t.Ui.TopBarDeckIcon),
        (nameof(Ui.TopBarExtraDeckIcon), t => t.Ui.TopBarExtraDeckIcon),
        (nameof(Ui.TopBarSettingIcon), t => t.Ui.TopBarSettingIcon),
        (nameof(Ui.CombatDrawIcon), t => t.Ui.CombatDrawIcon),
        (nameof(Ui.CombatDiscardIcon), t => t.Ui.CombatDiscardIcon),
        (nameof(Ui.RewardCommonCardIcon), t => t.Ui.RewardCommonCardIcon),
        (nameof(Ui.RewardUncommonCardIcon), t => t.Ui.RewardUncommonCardIcon),
        (nameof(Ui.RewardRareCardIcon), t => t.Ui.RewardRareCardIcon)
    ];

    public SkinTemplate SkinTemplate { get; }

    public SkinInfo(SkinTemplate skinTemplate) : this(skinTemplate, null)
    {
    }

    public SkinInfo(SkinTemplate skinTemplate, string? skinId)
    {
        var skinKey = skinId ?? skinTemplate.NameKey ?? "<unknown>";
        var paths = new Dictionary<string, string?>();
        foreach (var slot in VisualPathSlots)
        {
            paths[slot.Field] = NormalizePath(slot.Read(skinTemplate), skinKey, slot.Field);
        }

        var multiplayerVisual = new MultiplayerVisual(
            VisualScene: paths[nameof(MultiplayerVisual.VisualScene)],
            RestSiteScene: paths[nameof(MultiplayerVisual.RestSiteScene)],
            MerchantScene: paths[nameof(MultiplayerVisual.MerchantScene)],
            ArmPointingTexture: paths[nameof(MultiplayerVisual.ArmPointingTexture)],
            ArmRockTexture: paths[nameof(MultiplayerVisual.ArmRockTexture)],
            ArmPaperTexture: paths[nameof(MultiplayerVisual.ArmPaperTexture)],
            ArmScissorsTexture: paths[nameof(MultiplayerVisual.ArmScissorsTexture)],
            RestSiteAnimName: skinTemplate.MultiplayerVisual.RestSiteAnimName?.EmptyStringFilter(),
            MerchantAnimName: skinTemplate.MultiplayerVisual.MerchantAnimName?.EmptyStringFilter()
        );

        var multiplayerVfx = new MultiplayerVfx(
            MusicNote: paths[nameof(MultiplayerVfx.MusicNote)]
        );

        var ui = new Ui(
            EnergyCounterScene: paths[nameof(Ui.EnergyCounterScene)],
            MapMarker: paths[nameof(Ui.MapMarker)],
            MusicCardFrame: paths[nameof(Ui.MusicCardFrame)],
            TopBarGoldIcon: paths[nameof(Ui.TopBarGoldIcon)],
            TopBarHpIcon: paths[nameof(Ui.TopBarHpIcon)],
            TopBarFloorIcon: paths[nameof(Ui.TopBarFloorIcon)],
            TopBarAscensionIcon: paths[nameof(Ui.TopBarAscensionIcon)],
            TopBarMapIcon: paths[nameof(Ui.TopBarMapIcon)],
            TopBarDeckIcon: paths[nameof(Ui.TopBarDeckIcon)],
            TopBarExtraDeckIcon: paths[nameof(Ui.TopBarExtraDeckIcon)],
            TopBarSettingIcon: paths[nameof(Ui.TopBarSettingIcon)],
            CombatDrawIcon: paths[nameof(Ui.CombatDrawIcon)],
            CombatDiscardIcon: paths[nameof(Ui.CombatDiscardIcon)],
            RewardCommonCardIcon: paths[nameof(Ui.RewardCommonCardIcon)],
            RewardUncommonCardIcon: paths[nameof(Ui.RewardUncommonCardIcon)],
            RewardRareCardIcon: paths[nameof(Ui.RewardRareCardIcon)]
        );

        SkinTemplate = new SkinTemplate(multiplayerVisual, multiplayerVfx, ui, skinTemplate.Starting,
            skinTemplate.NameKey?.EmptyStringFilter(),
            skinTemplate.DescriptionKey?.EmptyStringFilter());
    }

    public IEnumerable<string> GetAllVisualResourcePaths()
    {
        foreach (var slot in VisualPathSlots)
        {
            var value = slot.Read(SkinTemplate);
            if (!string.IsNullOrEmpty(value))
                yield return value;
        }
    }

    private static readonly ConcurrentDictionary<(string Skin, string Field, string Path), byte> WarnedMissingPaths =
        new();

    /// <summary>空串归为未配置，不存在的资源降级为 null 并在注册期告警一次。</summary>
    private static string? NormalizePath(string? path, string skinId, string fieldName)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (ResourceLoader.Exists(path))
        {
            return path;
        }

        if (WarnedMissingPaths.TryAdd((skinId, fieldName, path), 0))
        {
            BangDreamInSpireCore.Logger.Warn(
                $"Skin({skinId}) 字段 {fieldName} 引用的资源不存在：{path}，已按未配置处理。");
        }

        return null;
    }

    public IEnumerable<CardModel> GetStartingDeck()
    {
        return SkinTemplate.Starting.StartingDeck == null
            ? []
            : IdsToModels<CardModel>(SkinTemplate.Starting.StartingDeck);
    }

    public IEnumerable<RelicModel> GetStartingRelics()
    {
        return SkinTemplate.Starting.StartingRelics == null
            ? []
            : IdsToModels<RelicModel>(SkinTemplate.Starting.StartingRelics);
    }

    public IEnumerable<CardModel> GetStartingExtraDeck()
    {
        return SkinTemplate.Starting.StartingExtraDeck == null
            ? []
            : IdsToModels<CardModel>(SkinTemplate.Starting.StartingExtraDeck);
    }

    public IEnumerable<PotionModel> GetStartingPotions()
    {
        return SkinTemplate.Starting.StartingPotions == null
            ? []
            : IdsToModels<PotionModel>(SkinTemplate.Starting.StartingPotions);
    }

    private static IEnumerable<T> IdsToModels<T>(IEnumerable<string> strings) where T : AbstractModel
    {
        if (!ModelFactories.TryGetValue(typeof(T), out var factory))
            yield break;
        var skinIds = strings.ToList();
        string? lastSearch = null;
        T? lastFind = null;
        foreach (var id in skinIds)
        {
            if (id == lastSearch && lastFind != null)
            {
                yield return lastFind;
            }
            else
            {
                lastSearch = id;
                lastFind = factory(id) as T;
                if (lastFind != null)
                    yield return lastFind;
                else
                    BangDreamInSpireCore.Logger.Error($"Not Find Model :ModelId.Entry={lastSearch}");
            }
        }
    }
}

// Json模板
// NameKey / DescriptionKey 是本地化键（gameplay_ui 表），不是显示文本；皮肤名与说明随语言切换。
public record SkinTemplate(
    MultiplayerVisual MultiplayerVisual,
    MultiplayerVfx MultiplayerVfx,
    Ui Ui,
    StartingInfo Starting,
    string? NameKey = null,
    string? DescriptionKey = null
);

// 可配置项 所有人可见的视觉资源
public record MultiplayerVisual(
    string? VisualScene = null,
    string? RestSiteScene = null,
    string? MerchantScene = null,
    string? ArmPointingTexture = null,
    string? ArmRockTexture = null,
    string? ArmPaperTexture = null,
    string? ArmScissorsTexture = null,
    string? RestSiteAnimName = null,
    string? MerchantAnimName = null
);

// 可配置项 所有人可见的特效资源
public record MultiplayerVfx(
    string? MusicNote = null
);

// 可配置项 仅本地可见的局内Ui资源
public record Ui(
    string? EnergyCounterScene = null,
    string? MusicCardFrame = null,
    string? MapMarker = null,
    string? TopBarGoldIcon = null,
    string? TopBarHpIcon = null,
    string? TopBarFloorIcon = null,
    string? TopBarAscensionIcon = null, // 可用性待定
    string? TopBarMapIcon = null,
    string? TopBarDeckIcon = null,
    string? TopBarExtraDeckIcon = null,
    string? TopBarSettingIcon = null,
    string? CombatDrawIcon = null,
    string? CombatDiscardIcon = null,
    string? RewardCommonCardIcon = null,
    string? RewardUncommonCardIcon = null,
    string? RewardRareCardIcon = null
);

// 可配置项 初始卡组、遗物、药水、额外牌组
public record StartingInfo(
    IEnumerable<string>? StartingDeck = null,
    IEnumerable<string>? StartingRelics = null,
    IEnumerable<string>? StartingPotions = null,
    IEnumerable<string>? StartingExtraDeck = null
);
