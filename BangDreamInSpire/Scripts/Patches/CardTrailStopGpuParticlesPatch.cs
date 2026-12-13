using Godot;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using STS2RitsuLib.Patching.Models;

namespace BangDreamInSpire.Scripts.Patches;

/// <summary>
/// 卡牌轨迹到站后停掉 GPU 音符粒子。
/// 本体 <c>NCardTrailVfx.StopParticles</c> 只把 <c>CpuParticles2D</c> 的 amount 降到 1，
/// mod 的音符粒子是 <c>GPUParticles2D</c>，不在范围内——牌到站后仍按原数量继续发射，
/// 直到根节点 0.5s 淡出。整手弃牌时十几个实例同时存在，会读成音符雨而不是「牌飞过去了」。
/// <c>FadeOut</c> 不是 virtual、<c>StopParticles</c> 是 private，只能用后置补丁。
/// </summary>
internal sealed class CardTrailStopGpuParticlesPatch : IPatchMethod
{
    public static string PatchId => "stop_card_trail_gpu_particles";

    private const string MusicNoteNodeName = "Sprites/MusicNote";

    public static bool IsCritical => false;

    public static ModPatchTarget[] GetTargets()
    {
        return [new ModPatchTarget(typeof(NCardTrailVfx), nameof(NCardTrailVfx.FadeOut))];
    }

    public static void Postfix(NCardTrailVfx __instance)
    {
        try
        {
            if (__instance.GetNodeOrNull<GpuParticles2D>(MusicNoteNodeName) is { } notes)
                notes.Emitting = false;
        }
        catch (Exception ex)
        {
            BangDreamInSpireCore.Logger.Warn($"Failed to stop card trail GPU particles: {ex}");
        }
    }
}
