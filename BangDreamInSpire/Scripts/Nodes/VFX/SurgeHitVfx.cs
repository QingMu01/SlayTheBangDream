using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>激荡的命中峰值随伤害触发，余音回程独立于传播幕。见 docs/mechanic-authoring.md 12.4。</summary>
[Tool]
public partial class SurgeHitVfx : Node2D
{
    private const string ScenePath = "res://BangDreamInSpire/scenes/vfx/surge_hit_vfx.tscn";
    private static readonly Vector2 DesignBodySize = new(320f, 300f);

    private const float ShardStart = 0.025f;
    private const float ShardLife = 0.23f;
    private const int MaxShards = 12;

    private readonly List<ShardTrack> _shards = [];
    private SoundWaveEcho _echo = null!;

    private ColorRect _front = null!;
    private Vector2 _frontBaseScale;

    private Vector2? _spawnWorld;
    private Vector2? _absorbWorld;
    private float _incomingAngle;
    private float _bodyFit = 1f;
    private int _index;
    private bool _isFinal;
    private int _echoCount = SoundWaveEcho.MaxNotes;
    private Tween? _tween;

    private sealed record ShardTrack(
        Sprite2D Node, Vector2 Direction, Vector2 BaseScale, Color BaseColor);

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

    [Export(PropertyHint.Range, "0,3,1")]
    public int PreviewIndex
    {
        get => _index;
        set
        {
            _index = Mathf.Clamp(value, 0, 3);
            if (VfxPreviewSupport.IsPreviewRun(this))
                Replay();
        }
    }

    public static SurgeHitVfx? Create(
        Creature target, Creature? caster, Creature? previousTarget, int index, bool isFinal, int echoCount)
    {
        if (TestMode.IsOn)
            return null;

        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(target) is not { } targetNode)
            return null;

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<SurgeHitVfx>();
        var targetPoint = targetNode.VfxSpawnPosition;
        var previous = previousTarget != null ? room.GetCreatureNode(previousTarget) : null;
        var casterNode = caster != null ? room.GetCreatureNode(caster) : null;
        var casterPoint = casterNode?.VfxSpawnPosition ?? targetPoint + new Vector2(-360f, -36f);
        var from = previous?.VfxSpawnPosition ?? casterPoint + SoundWaveChord.AnchorOffset;
        vfx.FitTarget(targetNode.Hitbox.Size);
        vfx.ConfigureStage(targetPoint, casterPoint, (targetPoint - from).Angle(), index, isFinal, echoCount);
        return vfx;
    }

    internal void FitTarget(Vector2 size)
    {
        var fit = size is { X: > 0f, Y: > 0f }
            ? (size.X / DesignBodySize.X + size.Y / DesignBodySize.Y) * 0.5f
            : 1f;
        _bodyFit = Mathf.Sqrt(Mathf.Clamp(fit, 0.55f, 1.9f));
    }

    public void ConfigureStage(
        Vector2 targetWorld, Vector2 casterWorld, float incomingAngle, int index, bool isFinal, int echoCount)
    {
        _spawnWorld = targetWorld;
        _absorbWorld = casterWorld + new Vector2(0f, -24f);
        _incomingAngle = incomingAngle;
        _index = Mathf.Clamp(index, 0, 3);
        _isFinal = isFinal;
        _echoCount = echoCount;
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _front = GetNode<ColorRect>("Front");
        _frontBaseScale = _front.Scale;
        _echo = new SoundWaveEcho(this);

        for (var i = 0; i < MaxShards; i++)
        {
            if (GetNodeOrNull<Sprite2D>($"Shards/Shard{i}") is not { } shard)
                continue;

            _shards.Add(new ShardTrack(shard, shard.Position, shard.Scale, shard.Modulate));
        }

        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();

        if (_spawnWorld is { } target)
            GlobalPosition = target;
        else if (VfxPreviewSupport.IsPreviewRun(this))
            SetUpPreview();

        ApplyGeometry();
        ApplyState(0f);
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, SoundWaveEcho.AbsorbEnd, SoundWaveEcho.AbsorbEnd);
        _tween.Finished += OnPlaybackFinished;
    }

    private void SetUpPreview()
    {
        VfxPreviewSupport.CenterForPreview(this);
        _absorbWorld = ToGlobal(new Vector2(-620f, -30f));
        _incomingAngle = 0f;
        _bodyFit = 1f;
        _isFinal = PreviewIndex >= 3;
        _echoCount = SoundWaveEcho.MaxNotes;
    }

    private void ApplyGeometry()
    {
        SoundWaveEcho.ConfigureQuad(_front, _front.Size);
        _front.Rotation = _incomingAngle;
        var absorb = _absorbWorld is { } point ? ToLocal(point) : new Vector2(-360f, -60f);
        _echo.Configure(absorb, _echoCount, 94f);
    }

    private void ApplyState(float time)
    {
        ApplyFront(time);
        ApplyShards(time);
        _echo.Apply(time);
    }

    private void ApplyFront(float time)
    {
        var local = Mathf.Clamp(time / (_isFinal ? 0.18f : 0.14f), 0f, 1f);
        _front.Visible = local < 1f;
        if (!_front.Visible)
            return;

        var weight = 0.82f + _index * 0.075f + (_isFinal ? 0.12f : 0f);
        var size = Mathf.Lerp(0.62f, 1.08f, EaseOutCubic(Mathf.Min(time / 0.055f, 1f)));
        _front.Scale = _frontBaseScale * (size * weight * _bodyFit);
        _front.SetInstanceShaderParameter("release", Mathf.SmoothStep(0.18f, 1f, local));
        _front.SetInstanceShaderParameter("intensity", 1f - Mathf.SmoothStep(0.42f, 1f, local));
    }

    private void ApplyShards(float time)
    {
        var count = 4 + 2 * _index + (_isFinal ? 3 : 0);
        var local = Mathf.Clamp((time - ShardStart) / ShardLife, 0f, 1f);
        var travel = Mathf.Lerp(0.22f, 0.64f, EaseOutCubic(local)) * _bodyFit;
        for (var i = 0; i < _shards.Count; i++)
        {
            var shard = _shards[i];
            shard.Node.Visible = i < count && time >= ShardStart && local < 1f;
            if (!shard.Node.Visible)
                continue;

            var direction = shard.Direction.Rotated(_incomingAngle);
            var offset = direction * travel;
            shard.Node.Position = new Vector2(offset.X, offset.Y * 0.67f + 14f * local * local);
            shard.Node.Rotation = direction.Angle() + Mathf.Pi * 0.25f;
            shard.Node.Scale = shard.BaseScale * Mathf.Lerp(0.90f, 0.20f, local);
            shard.Node.Modulate = shard.BaseColor with { A = shard.BaseColor.A * 0.76f * (1f - local * local) };
        }
    }

    private void OnPlaybackFinished()
    {
        if (VfxPreviewSupport.ShouldSelfFree(this))
        {
            this.QueueFreeSafely();
            return;
        }

        if (LoopPreview)
        {
            _index = (_index + 1) % 4;
            Replay();
        }
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);
}
