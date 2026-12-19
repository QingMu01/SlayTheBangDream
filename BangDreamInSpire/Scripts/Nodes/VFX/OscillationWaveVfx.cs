using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>震荡从同一个击弦点起振，弦振在群攻结算时一起收束。见 docs/mechanic-authoring.md 12.3。</summary>
[Tool]
public partial class OscillationWaveVfx : Node2D
{
    private const string ScenePath = "res://BangDreamInSpire/scenes/vfx/oscillation_wave_vfx.tscn";

    // 卡牌的 WithWaitBeforeHit 只包含飞行时间，角色攻击动画另计。
    public const float FrontTravelSeconds = 0.15f;
    private const float TailSeconds = 0.13f;

    private SoundWaveRibbon _ribbon = null!;
    private SoundWaveChord _chord = null!;
    private Vector2? _origin;
    private (Vector2 Point, Vector2 Size)[] _targets = [];
    private float _charge = 0.15f;
    private float _flight = FrontTravelSeconds;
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

    public static OscillationWaveVfx? Create(Creature caster, IReadOnlyCollection<Creature> targets)
    {
        if (TestMode.IsOn)
            return null;

        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(caster) is not { } casterNode)
            return null;

        var points = from target in targets
                     let node = room.GetCreatureNode(target)
                     where node != null
                     select (node.VfxSpawnPosition, node.Hitbox.Size);
        var delay = caster.Player?.Character.AttackAnimDelay ?? 0.15f;
        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<OscillationWaveVfx>();
        vfx.ConfigureTargets(casterNode.VfxSpawnPosition, points,
            SoundWaveChord.AttackAnimWait(delay, instant: 0f),
            SoundWaveChord.Wait(FrontTravelSeconds * 0.85f, FrontTravelSeconds, instant: 0f));
        return vfx;
    }

    internal void ConfigureTargets(Vector2 caster, IEnumerable<(Vector2 Point, Vector2 Size)> targets,
        float charge, float flight)
    {
        _origin = caster + SoundWaveChord.AnchorOffset;
        _targets = targets.ToArray();
        _charge = Mathf.Max(charge, 0f);
        _flight = Mathf.Max(flight, 0f);
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _ribbon = new SoundWaveRibbon(GetNode<Node2D>("Packet"));
        _chord = new SoundWaveChord(GetNode<ColorRect>("Chord"));
        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();
        if (_origin is { } origin)
            GlobalPosition = origin;
        else
            SetUpPreview();

        _chord.Place(Vector2.Zero);
        _ribbon.Configure(_targets.Select(target => (ToLocal(target.Point), target.Size)));
        ApplyState(0f);
        var duration = _charge + _flight + TailSeconds;
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, duration, duration);
        _tween.Finished += OnPlaybackFinished;
    }

    private void SetUpPreview()
    {
        if (VfxPreviewSupport.IsPreviewRun(this))
        {
            var (start, end) = VfxPreviewSupport.PreviewTravelSpan(this);
            GlobalPosition = start;
            var size = new Vector2(270f, 146f);
            _targets = [(end + new Vector2(-420f, 42f), size), (end + new Vector2(-170f, -48f), size), (end, size)];
        }
        else
            _targets = [(ToGlobal(new Vector2(700f, 0f)), new Vector2(320f, 220f))];
    }

    private void ApplyState(float time)
    {
        var sinceLaunch = time - _charge;
        var charge = _charge > 0f ? Mathf.Clamp(time / _charge, 0f, 1f) : 1f;
        var flight = _flight > 0f ? Mathf.Clamp(sinceLaunch / _flight, 0f, 1f) : 1f;
        var tail = Mathf.Clamp((sinceLaunch - _flight) / TailSeconds, 0f, 1f);
        _chord.Apply(sinceLaunch, charge);
        _ribbon.Apply(flight, tail);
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
