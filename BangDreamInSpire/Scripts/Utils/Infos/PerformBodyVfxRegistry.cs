using BangDreamInSpire.Scripts.Interfaces.CardAugment;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace BangDreamInSpire.Scripts.Utils.Infos;

/// <summary>
/// 演奏身印的登记表：键 → 场景路径。内容模组登记自己的身印场景，
/// 核心只负责在演奏时解析键并注入演奏者身体矩形。
/// </summary>
public static class PerformBodyVfxRegistry
{
    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> ScenePaths = new(StringComparer.Ordinal);
    private static readonly HashSet<string> PreloadRegistered = new(StringComparer.Ordinal);

    /// <summary>已登记的键（只读快照，供诊断与自检）。</summary>
    public static IReadOnlyDictionary<string, string> Entries
    {
        get
        {
            lock (Gate)
            {
                return new Dictionary<string, string>(ScenePaths, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>登记一个身印场景；键必须全局唯一。</summary>
    public static void Register(string key, string scenePath, bool preload = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(scenePath);

        lock (Gate)
        {
            if (!ScenePaths.TryAdd(key, scenePath))
            {
                throw new InvalidOperationException($"身印键 '{key}' 已被登记为 '{ScenePaths[key]}'。");
            }

            if (preload)
            {
                RequestPreload(key, scenePath);
            }
        }
    }

    /// <summary>解析键到场景路径；键为空或未登记返回 false。</summary>
    public static bool TryResolve(string? key, out string scenePath)
    {
        scenePath = string.Empty;
        if (string.IsNullOrWhiteSpace(key)) return false;

        lock (Gate)
        {
            return ScenePaths.TryGetValue(key, out scenePath!);
        }
    }

    /// <summary>在演奏者身上播放该牌的身印；失败静默跳过，不影响演奏结算。</summary>
    public static void TryPlay(CardModel card)
    {
        if (Engine.IsEditorHint()) return;
        if (card is not IPerformSlotVfxCard vfxCard) return;
        if (!TryResolve(vfxCard.PerformSlotVfxKey, out var scenePath)) return;
        if (NCombatRoom.Instance is not { } room) return;
        if (card.Owner?.Creature is not { } creature) return;

        var creatureNode = room.GetCreatureNode(creature);
        if (creatureNode == null || !GodotObject.IsInstanceValid(creatureNode)) return;

        var size = creatureNode.Hitbox.Size;
        if (size is not { X: > 0f, Y: > 0f }) return;
        if (!ResourceLoader.Exists(scenePath)) return;

        var node = BangDreamPreloadManager.GetScene(scenePath).Instantiate();
        if (node is not IPerformBodyVfx body)
        {
            BangDreamInSpireCore.Logger.Warn(
                $"身印场景 {scenePath} 的根节点未实现 IPerformBodyVfx，已跳过。");
            node.QueueFreeSafely();
            return;
        }

        body.ConfigureBody(creatureNode.Hitbox.GlobalPosition + size * 0.5f, size);
        room.CombatVfxContainer.AddChildSafely(node);
    }

    private static void RequestPreload(string key, string scenePath)
    {
        if (!PreloadRegistered.Add(key)) return;
        BangDreamPreloadManager.AddCustomCombatAsset($"perform_body_vfx_{key}", scenePath);
    }
}
