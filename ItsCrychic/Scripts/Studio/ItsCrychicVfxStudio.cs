#if TOOLS
using BangDreamInSpire.Scripts.Studio;
using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Interfaces.CharacterAugment;
using BangDreamInSpire.Scripts.Utils;
using Godot;
using ItsCrychic.Scripts.Character;
using ItsCrychic.Scripts.Character.PerformSchemes;
using ItsCrychic.Scripts.Nodes.VFX;

namespace ItsCrychic.Scripts.Studio;

/// <summary>内容包的舞台入口：复用核心 VfxStudio，解析内容场景并注入内容特效参数。
/// 文件名与类名避开核心工程的 VfxStudio，防止两个程序集在 Debug 运行时注册同一个脚本路径。</summary>
public partial class ItsCrychicVfxStudio : BangDreamInSpire.Scripts.Studio.VfxStudio
{
    protected override string EffectSceneRoot => "res://ItsCrychic/scenes/vfx/";

    protected override string DefaultPresetPath => "res://Studio/standard.json";

    private PerformChord _released;
    private bool HasFormAnimations => PlayerSkeleton is "res://ItsCrychic/themes/default_mutsumi.tres"
        or "res://ItsCrychic/themes/puppeteer_mutsumi.tres";

    protected override IPerformScheme CreateStudioPerformScheme()
    {
        ItsCrychic.RegisterPerformAreaVisuals();
        BangDreamPreloadManager.SetStudioSceneOverride(
            PreloadKey.PerformArea, "res://ItsCrychic/scenes/studio/perform_area.tscn");
        BangDreamPreloadManager.SetStudioSceneOverride(
            PreloadKey.PerformItem, "res://ItsCrychic/scenes/studio/perform_item.tscn");
        return new MutsumiPerformScheme();
    }

    protected override void Restart()
    {
        base.Restart();
        _released = PerformChord.None;
        if (HasFormAnimations) PlayPlayerAnimations("Idle");
    }

    protected override bool TryPlayOnStage(CanvasItem effect)
    {
        if (StudioPerformArea is not { } area) return false;
        if (effect is MutsumiPlaylistFreezeVfx)
        {
            _released = PerformChord.None;
            area.SetActivatedGroups(_released);
            area.SetFrozen(true);
            if (HasFormAnimations)
                PlayPlayerAnimations(WakabaMutsumi.HostSwitchOutAnim, WakabaMutsumi.DollSwitchInTrigger,
                    WakabaMutsumi.DollIdleTrigger);
            return true;
        }

        if (effect is not MutsumiGroupActivationVfx activation) return false;

        var chords = activation.PreviewChords;
        if (chords == PerformChord.None || (chords & ~PerformChord.All) != 0)
            throw new ArgumentException($"无效的和弦掩码 {chords}");

        if (_released == PerformChord.All) return true;
        area.SetFrozen(true);
        _released |= chords;
        area.SetActivatedGroups(_released);
        GD.Print($"[studio] chord={chords} released={_released} suspended={PerformChord.All & ~_released}");
        if (_released == PerformChord.All)
        {
            area.SetFrozen(false);
            if (HasFormAnimations)
                PlayPlayerAnimations(WakabaMutsumi.DollSwitchOutTrigger, "Start", "Idle");
        }
        return true;
    }

    protected override void Configure(Node2D effect, Cue cue, Vector2 start, Vector2 target)
    {
        base.Configure(effect, cue, start, target);
        var angle = (target - start).Angle();
        switch (effect)
        {
            case SurgeWaveVfx wave:
                var chord = StagePoint("player") + SoundWaveChord.AnchorOffset;
                var relay = cue.From != "player";
                var source = relay ? SurgeWaveVfx.RelayOrigin(start, target, StageSize(cue.From).X) : chord;
                wave.FitTarget(StageSize(cue.Target));
                wave.Configure(source, target, chord, cue.Index, cue.Hits, relay, cue.Charge,
                    SurgeWaveVfx.HitWaitStandard);
                break;
            case SurgeHitVfx hit:
                var origin = cue.From == "player" ? start + SoundWaveChord.AnchorOffset : start;
                hit.ConfigureStage(target, StagePoint("player"), (target - origin).Angle(), cue.Index,
                    cue.Index == cue.Hits - 1, cue.Echoes ?? SoundWaveEcho.MaxNotes);
                hit.FitTarget(StageSize(cue.Target));
                break;
            case OscillationWaveVfx wave:
                wave.ConfigureTargets(start, StageEnemyTargets, cue.Charge,
                    OscillationWaveVfx.FrontTravelSeconds);
                break;
            case OscillationHitVfx hit:
                hit.ConfigureHit(target, start, StageSize(cue.Target), cue.Echoes ?? 1);
                break;
            case TouchKeyShadowlessCastVfx cast:
                cast.ConfigureCast(start, target, cue.Charge);
                break;
            case TouchKeyShadowlessHitVfx hit:
                hit.ConfigureStage(1, angle);
                hit.FitTarget(StageSize(cue.Target));
                break;
            case TouchKeyShadowlessEchoVfx echo:
                echo.ConfigureStage(start - target + TouchKeyShadowlessEchoVfx.CasterAnchorLift);
                break;
            case PerformBodyVfx body:
                body.ConfigureBody(target, StageSize(cue.Target));
                break;
            case StrikeSakikoVfx strike:
                strike.ConfigureStage(target);
                break;
            case OblivionFormMoonVfx moon:
                moon.ConfigureStage(StageSize(cue.Target));
                break;
        }
    }
}
#endif
