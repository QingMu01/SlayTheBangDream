using Godot;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>震荡和激荡共用击弦位置、回弹曲线和攻击等待。见 docs/mechanic-authoring.md 12.3。</summary>
internal sealed class SoundWaveChord
{
    public static readonly Vector2 AnchorOffset = new(114f, -36f);

    private readonly ColorRect _chord;
    private readonly Polygon2D _core;
    private readonly Vector2 _coreBaseScale;
    private readonly Color _coreBaseColor;

    public SoundWaveChord(ColorRect chord)
    {
        _chord = chord;
        _core = chord.GetNode<Polygon2D>("Core");
        _coreBaseScale = _core.Scale;
        _coreBaseColor = _core.Color;
    }

    // TriggerAnim 和 WithWaitBeforeHit 都按 CustomScaledWait 计时，瞬时模式的接力仍需留出飞行时间。
    public static float AttackAnimWait(float delay, float instant = 0.05f) =>
        Wait(Mathf.Min(delay * 0.5f, 0.25f), delay, instant);

    public static float Wait(float fast, float standard, float instant = 0.05f) =>
        SaveManager.Instance?.PrefsSave?.FastMode switch
        {
            FastModeType.Fast => fast,
            FastModeType.Instant => instant,
            _ => standard
        };

    public void Place(Vector2 point, int strings = 1)
    {
        _chord.Position = point - _chord.PivotOffset + Vector2.Right * (strings - 1) * 6f;
        _chord.SetInstanceShaderParameter("front_count", (float)strings);
        _chord.SetInstanceShaderParameter("front_gap", 12f);
    }

    public void Apply(float sinceLaunch, float charge, float strength = 1f)
    {
        var release = Mathf.Clamp(sinceLaunch / 0.09f, 0f, 1f);
        var pull = Mathf.Sin(charge * Mathf.Pi * 0.5f);
        var recoil = Mathf.Sin(release * Mathf.Tau) * (1f - release);
        var bow = -16f * pull * (1f - release) + 24f * recoil;
        _chord.SetInstanceShaderParameter("bow", bow);
        _chord.SetInstanceShaderParameter("intensity", strength * (1f - release) * (0.25f + 0.75f * pull));
        _chord.SetInstanceShaderParameter("half_height", Mathf.Lerp(38f, 82f, pull));
        var snap = Mathf.Clamp(1f - Mathf.Abs(sinceLaunch) / 0.066f, 0f, 1f);
        _core.Scale = _coreBaseScale * (0.45f + snap * 0.75f);
        _core.Color = _coreBaseColor with { A = _coreBaseColor.A * strength * snap };
    }
}
