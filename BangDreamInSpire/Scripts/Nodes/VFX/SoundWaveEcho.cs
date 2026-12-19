using Godot;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>余音球与收束环共用一条时间轴，回程只负责视觉反馈。见 docs/mechanic-authoring.md 12.3。</summary>
internal sealed class SoundWaveEcho
{
    private const float NoteStart = 0.17f;
    private const float NoteStagger = 0.05f;
    private const float NoteFly = 0.26f;
    private const float AbsorbStart = 0.44f;
    public const float AbsorbEnd = 0.58f;
    public const int MaxNotes = 3;

    private static readonly Color[] BallShellColors =
    [
        new(0.45f, 0.72f, 1.00f),
        new(0.54f, 0.64f, 1.00f),
        new(0.40f, 0.79f, 1.00f),
    ];

    private readonly List<NoteTrack> _notes = [];
    private readonly Node2D _absorb;
    private readonly Sprite2D _absorbRing;
    private readonly Vector2 _absorbRingBaseScale;
    private readonly Color _absorbRingBaseColor;
    private int _echoCount;

    private sealed record NoteTrack(
        Node2D Node, Control Orb, Control Trail, float Delay,
        Vector2 P0, Vector2 P1, Vector2 Control);

    public SoundWaveEcho(Node2D root)
    {
        _absorb = root.GetNode<Node2D>("Absorb");
        _absorbRing = root.GetNode<Sprite2D>("Absorb/Ring");

        _absorbRingBaseScale = _absorbRing.Scale;
        _absorbRingBaseColor = _absorbRing.Modulate;

        for (var i = 0; i < MaxNotes; i++)
        {
            if (root.GetNodeOrNull<Node2D>($"Notes/Note{i}") is not { } note ||
                root.GetNodeOrNull<Control>($"Notes/Note{i}/Orb") is not { } orb ||
                root.GetNodeOrNull<Control>($"Notes/Note{i}/Trail") is not { } trail)
                continue;

            _notes.Add(new NoteTrack(note, orb, trail, 0f, Vector2.Zero, Vector2.Zero, Vector2.Zero));
        }
    }

    public void Configure(Vector2 absorb, int echoCount, float orbSize, float? groupBend = null)
    {
        _echoCount = Mathf.Clamp(echoCount, 0, MaxNotes);
        // 群攻的余音随声源远近错开，浅弧避开相邻目标的血条。
        var bendOffset = groupBend ?? 0f;
        var launch = new Vector2(0f, -6f);
        var travel = absorb - launch;
        var normal = new Vector2(-travel.Y, travel.X).Normalized();
        for (var i = 0; i < _notes.Count; i++)
        {
            var track = _notes[i];
            var bend = i switch
            {
                0 => 96f + bendOffset * 22f,
                1 => groupBend.HasValue ? 28f : -74f,
                _ => 52f
            };
            _notes[i] = track with
            {
                Delay = NoteStart + bendOffset * 0.018f + i * NoteStagger,
                P0 = launch + new Vector2(-8f + i * 14f, -14f + i * 10f),
                P1 = absorb + new Vector2(0f, i * -8f),
                Control = launch + travel * 0.5f + normal * bend,
            };

            var diameter = orbSize - i * 9f;
            var shell = BallShellColors[i % BallShellColors.Length];
            ConfigureQuad(track.Orb, new Vector2(diameter, diameter));
            track.Orb.SetInstanceShaderParameter("shell_color", shell);
            track.Orb.SetInstanceShaderParameter("core_color", (shell * 0.35f).Lerp(Colors.White, 0.72f));
            ConfigureQuad(track.Trail, new Vector2(diameter * 1.1f, diameter * 0.22f));
            // 让尾迹的前缘落在球壳内侧，避免在球心切出硬缝。
            track.Trail.Position -= Vector2.Right * (track.Trail.Size.X * 0.5f + diameter * 0.16f);
            track.Trail.SetInstanceShaderParameter("tint", shell);
        }

        _absorb.Position = absorb;
    }

    public static void ConfigureQuad(Control quad, Vector2 size)
    {
        quad.Position = -size * 0.5f;
        quad.Size = size;
        quad.PivotOffset = size * 0.5f;
        quad.SetInstanceShaderParameter("quad_size", size);
    }

    public void Apply(float time)
    {
        ApplyNotes(time);
        ApplyAbsorb(time);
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

    private static Vector2 QuadraticBezier(Vector2 p0, Vector2 control, Vector2 p1, float u)
    {
        var inverse = 1f - u;
        return inverse * inverse * p0 + 2f * inverse * u * control + u * u * p1;
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseInQuad(float x) => x * x;
}
