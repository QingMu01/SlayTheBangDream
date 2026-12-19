using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>震荡群攻的每个目标独立起振，余音回程与伤害结算解耦。见 docs/mechanic-authoring.md 12.3。</summary>
[Tool]
public partial class OscillationHitVfx : Node2D
{
    private const string ScenePath = "res://BangDreamInSpire/scenes/vfx/oscillation_hit_vfx.tscn";

    private SoundWaveImpact _impact = null!;
    private SoundWaveEcho _echo = null!;
    private (Vector2 Target, Vector2 Absorb)? _worldPoints;
    private Vector2? _previewAbsorb;
    private float _incomingAngle;
    private float _bodyFit = 1f;
    private int _noteCount = 1;
    private Tween? _tween;

    [Export]
    public bool Play
    {
        get => false;
        set
        {
            if (value)
                Replay();
        }
    }

    [Export] public bool LoopPreview { get; set; } = true;

    public static OscillationHitVfx? Create(Creature target, Creature? caster, int perEnemyGain)
    {
        if (TestMode.IsOn)
            return null;

        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(target) is not { } targetNode)
            return null;

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<OscillationHitVfx>();
        var casterNode = caster != null ? room.GetCreatureNode(caster) : null;
        var point = targetNode.VfxSpawnPosition;
        var casterPoint = casterNode?.VfxSpawnPosition ?? point + new Vector2(-360f, -16f);
        vfx.ConfigureHit(point, casterPoint, targetNode.Hitbox.Size, perEnemyGain);
        return vfx;
    }

    internal void ConfigureHit(Vector2 target, Vector2 caster, Vector2 size, int noteCount)
    {
        _worldPoints = (target, caster + new Vector2(0f, -24f));
        _incomingAngle = (target - caster - SoundWaveChord.AnchorOffset).Angle();
        var fit = size is { X: > 0f, Y: > 0f } ? (size.X / 320f + size.Y / 300f) * 0.5f : 1f;
        _bodyFit = Mathf.Sqrt(Mathf.Clamp(fit, 0.55f, 1.9f));
        _noteCount = noteCount;
        if (IsNodeReady())
            Replay();
    }

    /// <summary>单场景调试接受相对命中点的局部回程终点。</summary>
    public void ConfigureStage(Vector2 casterLocal, float incomingAngle, float bodyFit = 1f, int noteCount = 1)
    {
        _worldPoints = null;
        _previewAbsorb = casterLocal;
        _incomingAngle = incomingAngle;
        _bodyFit = bodyFit;
        _noteCount = noteCount;
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _impact = new SoundWaveImpact(this);
        _echo = new SoundWaveEcho(this);

        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();
        var absorb = _previewAbsorb ?? new Vector2(-360f, -60f);
        if (_worldPoints is { } points)
        {
            GlobalPosition = points.Target;
            absorb = ToLocal(points.Absorb);
        }
        else if (VfxPreviewSupport.IsPreviewRun(this))
        {
            VfxPreviewSupport.CenterForPreview(this);
            Position += new Vector2(220f, 0f);
            absorb = _previewAbsorb ?? new Vector2(-620f, -30f);
        }

        _impact.Configure(absorb, _incomingAngle, _bodyFit);
        _echo.Configure(absorb, _noteCount, 78f, _impact.Bend);

        ApplyState(0f);
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, SoundWaveEcho.AbsorbEnd, SoundWaveEcho.AbsorbEnd);
        _tween.Finished += OnPlaybackFinished;
    }

    private void ApplyState(float time)
    {
        _impact.Apply(time);
        _echo.Apply(time);
    }

    private void OnPlaybackFinished()
    {
        if (VfxPreviewSupport.ShouldSelfFree(this))
        {
            this.QueueFreeSafely();
            return;
        }

        if (LoopPreview)
            Replay();
    }
}
