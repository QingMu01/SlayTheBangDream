using BangDreamInSpire.Scripts.Extensions;
using BangDreamInSpire.Scripts.Interfaces.CharacterAugment;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace BangDreamInSpire.Scripts.Utils;

public static class BangDreamPreloadManager
{
    private static readonly Lock RegistrationLock = new();
    private static readonly Dictionary<string, string> CustomCommonAssets = new();
    private static readonly Dictionary<string, string> CustomCombatAssets = new();
    private static readonly Dictionary<PreloadKey, string> StudioSceneOverrides = new();
    private static IReadOnlySet<string> _preparedCombatVisualAssets = new HashSet<string>();
    private static AssetScope _currentScope = AssetScope.MainMenu;

    internal static readonly Dictionary<PreloadKey, string> SceneAssets = new()
    {
        { PreloadKey.PerformItem, "res://BangDreamInSpire/scenes/perform_item.tscn" },
        { PreloadKey.PerformArea, "res://BangDreamInSpire/scenes/perform_area.tscn" },
        { PreloadKey.LingeredOrbitVfx, "res://BangDreamInSpire/scenes/vfx/lingered_orbit_vfx.tscn" },
        { PreloadKey.CharacterSelector, "res://BangDreamInSpire/scenes/character_selector/character_selector.tscn" },
        { PreloadKey.CharacterButton, "res://BangDreamInSpire/scenes/character_selector/character_button.tscn" },
        { PreloadKey.AscensionPanel, "res://BangDreamInSpire/scenes/character_selector/ascension_panel.tscn" },
        { PreloadKey.SkinSelector, "res://BangDreamInSpire/scenes/character_selector/skin_selector.tscn" },
        { PreloadKey.HeadTip, "res://BangDreamInSpire/scenes/head_tip.tscn" },
        { PreloadKey.MainMenuEnvironmentCharacter, "res://BangDreamInSpire/scenes/main_menu/environment_character.tscn" },
    };

    private static readonly HashSet<PreloadKey> MainMenuSceneKeys =
    [
        PreloadKey.CharacterSelector,
        PreloadKey.CharacterButton,
        PreloadKey.AscensionPanel,
        PreloadKey.SkinSelector,
        PreloadKey.MainMenuEnvironmentCharacter
    ];

    private static readonly HashSet<PreloadKey> CombatSceneKeys =
    [
        PreloadKey.PerformItem,
        PreloadKey.PerformArea,
        PreloadKey.LingeredOrbitVfx,
        PreloadKey.HeadTip
    ];

    private static readonly HashSet<string> CombatAssets =
    [
        "res://BangDreamInSpire/images/sceneui/default_portrait.png",
        "res://BangDreamInSpire/shaders/color_overlay.gdshader",
        "res://BangDreamInSpire/scenes/merchant/extra_card_merchant_inventory.tscn",
        // 战斗资源随房间预载，避免首次使用时在主线程同步加载。
        "res://BangDreamInSpire/images/sceneui/music_reward.png",
        // 破绽常驻贴图随战斗预载，避免首次破绽时在主线程同步加载。
        "res://BangDreamInSpire/images/vfx/weakness_break/weakness_break_cracks.png",
        "res://images/vfx/vfx_rock_shatter/vfx_rock_shatter_shine_01.png",
        "res://images/vfx/common/common_outward_streaks.png",
        // 冻结与分组激活贴图随 run 预载。
        "res://BangDreamInSpire/images/vfx/flying_music_note/glow_soft.png",
        "res://BangDreamInSpire/images/vfx/star_270_1.png"
    ];

    /// <summary>主菜单界面资源在 logo 期间预载；角色资源由内容模组注册。</summary>
    private static readonly HashSet<string> MainMenuEssentialAssets = [];

    internal static readonly HashSet<string> VfxAssets =
    [
        // 无实例化点的场景不预载，避免占用 run 预算。
        "res://BangDreamInSpire/scenes/vfx/perform_flash_vfx.tscn"
    ];

    internal static void PrepareCombatAssets(IEnumerable<Player> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var visualAssets = GetPlayerVisualAssetPaths(players);
        lock (RegistrationLock)
        {
            _preparedCombatVisualAssets = visualAssets;
            _currentScope = AssetScope.Run;
        }
    }

    internal static IReadOnlySet<string> GetAssetsForSession(string sessionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionName);

        if (sessionName is "MainMenuEssentials")
        {
            SetMainMenuScope();
            return GetMainMenuEssentialPaths();
        }

        if (sessionName is "Common" or "MainMenu")
        {
            SetMainMenuScope();
            return GetMainMenuAssetPaths();
        }

        lock (RegistrationLock)
        {
            if (sessionName.StartsWith("characters=", StringComparison.Ordinal))
            {
                _currentScope = AssetScope.Run;
            }

            if (_currentScope != AssetScope.Run)
            {
                return new HashSet<string>();
            }
        }

        return GetRunAssetPaths();
    }

    public static void AddCustomCommonAsset(string name, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (RegistrationLock)
        {
            CustomCommonAssets.Add(name, path);
        }
    }

    public static void AddCustomCombatAsset(string name, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (RegistrationLock)
        {
            CustomCombatAssets.Add(name, path);
        }
    }
    
    public static T GetAsset<T>(string path) where T : Resource
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return PreloadManager.Cache.GetAsset<T>(path);
    }

    public static PackedScene GetScene(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return PreloadManager.Cache.GetScene(path);
    }

    /// <summary>VFX Studio 可替换节点场景路径，战斗运行时继续使用模组正式场景。</summary>
    public static void SetStudioSceneOverride(PreloadKey key, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        StudioSceneOverrides[key] = path;
    }

    internal static string GetScenePath(PreloadKey key)
    {
        return StudioSceneOverrides.GetValueOrDefault(key) ?? SceneAssets[key];
    }

    internal static bool HasStudioSceneOverride(PreloadKey key) => StudioSceneOverrides.ContainsKey(key);

    public static Texture2D GetTexture2D(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return PreloadManager.Cache.GetTexture2D(path);
    }

    public static Material GetMaterial(string path)
    {
        return GetAsset<Material>(path);
    }

    public static Shader GetShader(string path)
    {
        return GetAsset<Shader>(path);
    }

    /// <summary>logo 期间预载主菜单创建所需资源。</summary>
    private static HashSet<string> GetMainMenuEssentialPaths()
    {
        var assets = GetScenePaths(MainMenuSceneKeys);
        assets.UnionWith(MainMenuEssentialAssets);
        lock (RegistrationLock)
        {
            assets.UnionWith(CustomCommonAssets.Values);
        }

        return assets;
    }

    private static HashSet<string> GetMainMenuAssetPaths()
    {
        var assets = GetScenePaths(MainMenuSceneKeys);
        lock (RegistrationLock)
        {
            assets.UnionWith(CustomCommonAssets.Values);
        }

        foreach (var character in ModelDb.AllCharacters)
        {
            if (character is IBangDreamMateData mateData)
            {
                AddIfNotEmpty(assets, mateData.SelectPoster);
                AddIfNotEmpty(assets, mateData.SelectLogo);
            }

            if (character is IGroupableCharacter groupableCharacter)
            {
                AddIfNotEmpty(assets, groupableCharacter.Group.GetGroupSelectIcon());
            }

            if (character is not ISkinSupportCharacter skinSupportCharacter)
            {
                continue;
            }

            foreach (var skinPath in skinSupportCharacter.CharacterSkinList)
            {
                var visualScene = SkinManager.GetSkinInfo(skinPath)?.SkinTemplate.MultiplayerVisual.VisualScene;
                AddIfNotEmpty(assets, visualScene);
            }
        }

        return assets;
    }

    private static HashSet<string> GetRunAssetPaths()
    {
        IReadOnlySet<string> visualAssets;
        lock (RegistrationLock)
        {
            visualAssets = _preparedCombatVisualAssets;
        }

        var assets = GetScenePaths(CombatSceneKeys);
        assets.UnionWith(VfxAssets);
        assets.UnionWith(CombatAssets);
        assets.UnionWith(visualAssets);
        lock (RegistrationLock)
        {
            assets.UnionWith(CustomCombatAssets.Values);
        }

        return assets;
    }

    private static HashSet<string> GetPlayerVisualAssetPaths(IEnumerable<Player> players)
    {
        var assets = new HashSet<string>();
        foreach (var player in players)
        {
            var currentSkin = SkinManager.ResolvePlayerSkin(player);
            if (currentSkin != null)
            {
                assets.UnionWith(currentSkin.GetAllVisualResourcePaths());
            }
        }

        return assets;
    }

    private static HashSet<string> GetScenePaths(IEnumerable<PreloadKey> keys)
    {
        return keys.Select(key => SceneAssets[key]).ToHashSet();
    }

    private static void AddIfNotEmpty(HashSet<string> assets, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            assets.Add(path);
        }
    }

    private static void SetMainMenuScope()
    {
        lock (RegistrationLock)
        {
            _currentScope = AssetScope.MainMenu;
            _preparedCombatVisualAssets = new HashSet<string>();
        }
    }

    private enum AssetScope
    {
        MainMenu,
        Run
    }
}

public enum PreloadKey
{
    PerformItem,
    PerformArea,
    LingeredOrbitVfx,
    CharacterSelector,
    CharacterButton,
    AscensionPanel,
    SkinSelector,
    HeadTip,
    MainMenuEnvironmentCharacter
}

public static class PreloadKeyExtensions
{
    public static string? GetPath(this PreloadKey key)
    {
        return BangDreamPreloadManager.SceneAssets.ContainsKey(key)
            ? BangDreamPreloadManager.GetScenePath(key)
            : null;
    }

    public static PackedScene GetScene(this PreloadKey key)
    {
        if (!BangDreamPreloadManager.SceneAssets.ContainsKey(key))
        {
            throw new ArgumentOutOfRangeException(nameof(key), $"Key {key} not found");
        }

        var path = BangDreamPreloadManager.GetScenePath(key);
        if (BangDreamPreloadManager.HasStudioSceneOverride(key))
        {
            return GD.Load<PackedScene>(path) ?? throw new InvalidOperationException($"无法加载 Studio 场景 {path}");
        }

        return BangDreamPreloadManager.GetScene(path);
    }
}
