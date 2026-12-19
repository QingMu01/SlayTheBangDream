using Godot;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>同一拍内，各个落点的驻波方向和衰减取决于声源距离。见 docs/mechanic-authoring.md 12.3。</summary>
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

    public void Configure(Vector2 absorb, float angle, float bodyFit)
    {
        // 同屏目标共用伤害时刻，固定相位差让重播和单帧检查可复现。
        var phase = absorb.Length() * 0.014f;
        Bend = Mathf.Cos(phase);
        var pitch = Mathf.Sin(phase);
        _duration = 0.218f + Bend * 0.052f;
        _size = bodyFit * (1f + pitch * 0.12f);

        _front.Rotation = angle + Bend * 0.43f;
        _fringe.Rotation = angle - pitch * 0.42f + 0.14f * Bend;
        _fringe.Scale = new Vector2(1f - Bend * 0.12f, 0.90f + Bend * 0.10f) * _size;
        _front.SetInstanceShaderParameter("phase", phase);
        _fringe.SetInstanceShaderParameter("phase", phase);
    }

    public void Apply(float time)
    {
        var local = Mathf.Clamp(time / _duration, 0f, 1f);
        _front.Visible = _fringe.Visible = local < 1f;
        if (!_front.Visible)
            return;

        var pop = Mathf.SmoothStep(0f, 0.26f + 0.10f * Bend, local);
        var damping = Mathf.SmoothStep(0.27f, 0.86f, local);
        _front.Scale = Vector2.One * (_size * (0.58f + 0.58f * pop - 0.32f * damping));
        _front.SetInstanceShaderParameter("release", local);
        _front.SetInstanceShaderParameter("intensity", 1f - damping);
        _fringe.SetInstanceShaderParameter("release", local);
        _fringe.SetInstanceShaderParameter("intensity", (0.35f + 0.65f * pop) * (1f - Mathf.SmoothStep(0.45f, 1f, local)));
    }
}
