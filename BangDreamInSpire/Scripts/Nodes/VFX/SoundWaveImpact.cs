using Godot;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>声波落点处的短闪和飞散火花。见 docs/mechanic-authoring.md 12.3。</summary>
internal sealed class SoundWaveImpact
{
    private readonly ColorRect _front;
    private readonly ColorRect _fringe;
    private float _duration;
    private float _size;

    public float Bend { get; private set; }

    public SoundWaveImpact(Node2D root)
    {
        _front = root.GetNode<ColorRect>("Front");
        _fringe = root.GetNode<ColorRect>("Fringe");
        SoundWaveEcho.ConfigureQuad(_front, _front.Size);
        SoundWaveEcho.ConfigureQuad(_fringe, _fringe.Size);
    }

    public static float Fit(Vector2 size)
    {
        var fit = size is { X: > 0f, Y: > 0f } ? (size.X / 320f + size.Y / 300f) * 0.5f : 1f;
        return Mathf.Sqrt(Mathf.Clamp(fit, 0.55f, 1.9f));
    }

    public void Configure(Vector2 absorb, float angle, float bodyFit, int level = 0, bool finale = false)
    {
        // 距离决定散射方向，多目标同拍受击也能保留每一处的轮廓。
        var phase = absorb.Length() * 0.014f + level * 1.47f;
        Bend = Mathf.Cos(phase);
        var tilt = Mathf.Sin(phase);
        _duration = 0.21f + Bend * 0.041f + level * 0.013f + (finale ? 0.046f : 0f);
        _size = bodyFit * (1f + tilt * 0.12f + level * 0.068f + (finale ? 0.16f : 0f));

        _front.Rotation = angle + Bend * 0.55f;
        _fringe.Rotation = Mathf.Sin(angle) * 0.20f + tilt * 0.10f;
        _fringe.Scale = Vector2.One * _size;
        _front.SetInstanceShaderParameter("phase", phase);
        _fringe.SetInstanceShaderParameter("phase", phase);
        _fringe.SetInstanceShaderParameter("count", 7f + Mathf.Round(tilt * 1.5f) + level * 2f);
        _fringe.SetInstanceShaderParameter("finale", finale);
    }

    public void Apply(float time)
    {
        var age = Mathf.Clamp(time / _duration, 0f, 1f);
        _front.Visible = age < 0.58f;
        if (_front.Visible)
        {
            var pop = Mathf.SmoothStep(0f, 0.17f + 0.07f * Bend, age);
            var collapse = Mathf.SmoothStep(0.20f, 0.58f, age);
            _front.Scale = Vector2.One * (_size * (0.64f + 0.49f * pop - 0.95f * collapse));
            _front.SetInstanceShaderParameter("intensity", 1f - collapse);
        }

        _fringe.Visible = age < 1f;
        _fringe.SetInstanceShaderParameter("release", age);
    }
}
