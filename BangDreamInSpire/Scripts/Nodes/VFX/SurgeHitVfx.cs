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

    private const float NoteStart = 0.17f;
    private const float NoteStagger = 0.05f;
    private const float NoteFly = 0.26f;
    private const float AbsorbStart = 0.44f;
    private const float AbsorbEnd = 0.58f;
    private const int MaxNotes = 3;

    private static readonly Color[] BallShellColors =
    [
        new(0.45f, 0.72f, 1.00f),
        new(0.54f, 0.64f, 1.00f),
        new(0.40f, 0.79f, 1.00f),
    ];

    private readonly List<ShardTrack> _shards = [];
    private readonly List<NoteTrack> _notes = [];

    private ColorRect _front = null!;
    private Vector2 _frontBaseScale;
    private Node2D _absorb = null!;
    private Sprite2D _absorbRing = null!;
    private Vector2 _absorbRingBaseScale;
    private Color _absorbRingBaseColor;

    private Vector2? _spawnWorld;
    private Vector2? _absorbWorld;
    private float _incomingAngle;
    private float _bodyFit = 1f;
    private int _index;
    private bool _isFinal;
    private int _echoCount = MaxNotes;
    private Tween? _tween;

    private sealed record ShardTrack(
        Sprite2D Node, Vector2 Direction, Vector2 BaseScale, Color BaseColor);

    private sealed record NoteTrack(
        Node2D Node, Control Orb, Control Trail, float Delay,
        Vector2 P0, Vector2 P1, Vector2 Control);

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
        var from = previous?.VfxSpawnPosition ?? casterPoint + SurgeWaveVfx.ChordAnchorOffset;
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
        _echoCount = Mathf.Clamp(echoCount, 0, MaxNotes);
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _front = GetNode<ColorRect>("Front");
        _frontBaseScale = _front.Scale;
        _absorb = GetNode<Node2D>("Absorb");
        _absorbRing = GetNode<Sprite2D>("Absorb/Ring");

        _absorbRingBaseScale = _absorbRing.Scale;
        _absorbRingBaseColor = _absorbRing.Modulate;

        for (var i = 0; i < MaxShards; i++)
        {
            if (GetNodeOrNull<Sprite2D>($"Shards/Shard{i}") is not { } shard)
                continue;

            _shards.Add(new ShardTrack(shard, shard.Position, shard.Scale, shard.Modulate));
        }

        for (var i = 0; i < MaxNotes; i++)
        {
            if (GetNodeOrNull<Node2D>($"Notes/Note{i}") is not { } note ||
                GetNodeOrNull<Control>($"Notes/Note{i}/Orb") is not { } orb ||
                GetNodeOrNull<Control>($"Notes/Note{i}/Trail") is not { } trail)
                continue;

            _notes.Add(new NoteTrack(note, orb, trail, 0f, Vector2.Zero, Vector2.Zero, Vector2.Zero));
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
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, AbsorbEnd, AbsorbEnd);
        _tween.Finished += OnPlaybackFinished;
    }

    private void SetUpPreview()
    {
        VfxPreviewSupport.CenterForPreview(this);
        _absorbWorld = ToGlobal(new Vector2(-620f, -30f));
        _incomingAngle = 0f;
        _bodyFit = 1f;
        _isFinal = PreviewIndex >= 3;
        _echoCount = MaxNotes;
    }

    private void ApplyGeometry()
    {
        ConfigureQuad(_front, _front.Size);
        _front.Rotation = _incomingAngle;
        var launch = new Vector2(0f, -6f);
        var absorb = _absorbWorld is { } point ? ToLocal(point) : new Vector2(-360f, -60f);
        var travel = absorb - launch;
        var normal = new Vector2(-travel.Y, travel.X).Normalized();
        for (var i = 0; i < _notes.Count; i++)
        {
            var track = _notes[i];
            var bend = (i % 2 == 0 ? 1f : -1f) * Mathf.Lerp(96f, 52f, i / 2f);
            _notes[i] = track with
            {
                Delay = NoteStart + i * NoteStagger,
                P0 = launch + new Vector2(-8f + i * 14f, -14f + i * 10f),
                P1 = absorb + new Vector2(0f, i * -8f),
                Control = launch + travel * 0.5f + normal * bend,
            };

            var orbSize = OrbSizeFor(i);
            var shell = BallShellColors[i % BallShellColors.Length];
            ConfigureQuad(track.Orb, new Vector2(orbSize, orbSize));
            track.Orb.SetInstanceShaderParameter("shell_color", shell);
            track.Orb.SetInstanceShaderParameter("core_color", (shell * 0.35f).Lerp(Colors.White, 0.72f));
            ConfigureQuad(track.Trail, new Vector2(orbSize * 1.1f, orbSize * 0.22f));
            // 让尾迹的前缘落在球壳内侧，避免在球心切出硬缝。
            track.Trail.Position -= Vector2.Right * (track.Trail.Size.X * 0.5f + orbSize * 0.16f);
            track.Trail.SetInstanceShaderParameter("tint", shell);
        }

        _absorb.Position = absorb;
    }

    private static void ConfigureQuad(Control quad, Vector2 size)
    {
        quad.Position = -size * 0.5f;
        quad.Size = size;
        quad.PivotOffset = size * 0.5f;
        quad.SetInstanceShaderParameter("quad_size", size);
    }

    private void ApplyState(float time)
    {
        ApplyFront(time);
        ApplyShards(time);
        ApplyNotes(time);
        ApplyAbsorb(time);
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

    private void ApplyNotes(float time)
    {
        for (var i = 0; i < _notes.Count; i++)
        {
            var note = _notes[i];
            var local = Mathf.Clamp((time - note.Delay) / NoteFly, 0f, 1f);
            var visible = i < _echoCount && time >= note.Delay && local < 1f;
            note.Node.Visible = visible;
            if (!visible)
                continue;

            var u = Mathf.Lerp(local, EaseInQuad(local), 0.55f);
            var position = QuadraticBezier(note.P0, note.Control, note.P1, u);
            var travelDirection = QuadraticBezier(note.P0, note.Control, note.P1,
                Mathf.Min(u + 0.04f, 1f)) - position;
            position.Y += Mathf.Sin(local * Mathf.Pi * 2f) * 4f;
            note.Node.Position = position;

            var travelUnit = travelDirection.LengthSquared() > 0.001f
                ? travelDirection.Normalized()
                : Vector2.Left;

            note.Node.Rotation = travelUnit.Angle();
            var pop = Mathf.Lerp(0.55f, 1f, Mathf.Clamp(local / 0.22f, 0f, 1f));
            var shrink = Mathf.Lerp(1f, 0.68f, Mathf.Clamp((local - 0.72f) / 0.28f, 0f, 1f));
            var size = pop * shrink;
            note.Node.Scale = new Vector2(size * 1.1f, size * 0.93f);

            var fadeIn = Mathf.Clamp(local / 0.14f, 0f, 1f);
            var fadeOut = 1f - Mathf.Clamp((local - 0.84f) / 0.16f, 0f, 1f);
            // 两支回波 shader 会覆盖 COLOR，须分别驱动透明度。
            var alpha = fadeIn * fadeOut;
            note.Orb.SetInstanceShaderParameter("phase", local + i * 0.23f);
            note.Orb.SetInstanceShaderParameter("intensity", alpha);
            note.Trail.SetInstanceShaderParameter("strength", 0.56f * alpha);
        }
    }

    private void ApplyAbsorb(float time)
    {
        var local = Mathf.Clamp((time - AbsorbStart) / (AbsorbEnd - AbsorbStart), 0f, 1f);
        var visible = _echoCount > 0 && time >= AbsorbStart && local < 1f;
        _absorb.Visible = visible;
        if (!visible)
            return;

        var pop = Mathf.Sin(Mathf.Pi * Mathf.Clamp(local * 1.4f, 0f, 1f));
        _absorbRing.Scale = _absorbRingBaseScale * Mathf.Lerp(1.4f, 0.25f, EaseOutCubic(local));
        _absorbRing.Modulate = _absorbRingBaseColor with { A = _absorbRingBaseColor.A * pop };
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

    private static float OrbSizeFor(int index) => 94f - index * 9f;

    private static Vector2 QuadraticBezier(Vector2 p0, Vector2 control, Vector2 p1, float u)
    {
        var inverse = 1f - u;
        return inverse * inverse * p0 + 2f * inverse * u * control + u * u * p1;
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseInQuad(float x) => x * x;
}
