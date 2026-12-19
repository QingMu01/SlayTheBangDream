using Godot;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>弦振沿相邻落点连续传播，波长按局部像素计算。见 docs/mechanic-authoring.md 12.3。</summary>
internal sealed class SoundWaveRibbon(Node2D packet)
{
    private const float HalfHeight = 112f;
    private readonly List<ColorRect> _spans = [];
    private float _length;

    public void Configure(IEnumerable<(Vector2 Point, Vector2 Size)> targets, int level = 0)
    {
        _spans.Clear();
        _length = 0f;
        // 角色两侧可同时有敌人，两边的传播都从琴键开始。
        foreach (var side in targets.GroupBy(target => target.Point.X < 0f))
        {
            var start = Vector2.Zero;
            var distance = 0f;
            foreach (var (point, size) in side.OrderBy(target => Mathf.Abs(target.Point.X)))
            {
                var delta = point - start;
                var length = delta.Length();
                if (length < 1f)
                    continue;

                var span = NextSpan();
                // 相邻画布共用垂直边界，避免声纹经过高低不同的目标时出现接缝。
                var quarterTurn = Mathf.Pi * 0.5f;
                span.Rotation = Mathf.Round(delta.Angle() / quarterTurn) * quarterTurn;
                var run = delta.Rotated(-span.Rotation);
                span.Size = new Vector2(run.X, 2f * HalfHeight + Mathf.Abs(run.Y));
                span.PivotOffset = new Vector2(0f, (span.Size.Y - run.Y) * 0.5f);
                span.Position = start - span.PivotOffset;
                span.SetInstanceShaderParameter("span", new Vector4(distance, length, run.Y, span.Size.Y));
                span.SetInstanceShaderParameter("level", (float)level);
                span.SetInstanceShaderParameter("amplitude", Mathf.Clamp(size.Y * 0.30f, 30f, 60f));
                distance += length;
                start = point;
            }

            _length = Mathf.Max(_length, distance);
        }

        for (var i = _spans.Count; i < packet.GetChildCount(); i++)
            packet.GetChild<ColorRect>(i).Hide();
    }

    private ColorRect NextSpan()
    {
        if (packet.GetChildCount() == _spans.Count)
            packet.AddChild(packet.GetChild<ColorRect>(0).Duplicate(0));

        var span = packet.GetChild<ColorRect>(_spans.Count);
        span.Show();
        _spans.Add(span);
        return span;
    }

    public void Apply(float flight, float tail)
    {
        packet.Visible = flight > 0f && tail < 1f;
        if (!packet.Visible)
            return;

        var progress = new Vector3((_length + 32f) * flight, flight, tail);
        foreach (var span in _spans)
            span.SetInstanceShaderParameter("progress", progress);
    }
}
