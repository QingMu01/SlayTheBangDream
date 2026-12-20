using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Utils;
using BangDreamInSpire.Scripts.Utils.Infos;
using Godot;
using ItsCrychic.Scripts.Utils;
using MegaCrit.Sts2.Core.Helpers;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>每个和弦独立悬挂。收线期间沿用松开前的挂点，避免跟着已回正的歌单跳动。</summary>
[Tool]
public partial class MutsumiPlaylistFreezeVfx : Node2D, IPerformAreaFreezeVisual
{
    public const string NodeName = "PlaylistFreezeVfx";
    public Node2D View => this;

    private const float HangDuration = 0.32f;
    private const float ReleaseDelayMax = 0.08f;
    private const float ReleaseDurationMin = 0.26f;
    private const float ReleaseDurationMax = 0.34f;
    private const float StrandReleaseDelayMax = 0.07f;
    private static readonly Color Shadow = new("#211628");
    private static readonly Color Silk = new("#e0d6ff");

    private sealed class Suspension(PerformRowGroup group)
    {
        public PerformRowGroup Layout = group;
        public float Height;
        public float Hang;
        public float Release;
        public float ReleaseElapsed;
        public float ReleaseDelay;
        public float ReleaseDuration;
        public float FirstStrandReleaseDelay;
        public float SecondStrandReleaseDelay;
        public bool Releasing;
    }

    private readonly Dictionary<PerformChord, Suspension> _suspensions = [];
    private readonly Vector2[] _corners = new Vector2[4];
    private readonly Vector2[] _strand = new Vector2[12];
    private readonly Color[] _colors = new Color[12];
    private Tween? _previewTween;
    private bool _hiding;
    private int _previewGroupRows = 1;

    [Export]
    public bool Play
    {
        get => false;
        set { if (value) Replay(); }
    }

    [Export] public bool LoopPreview { get; set; } = true;

    [Export(PropertyHint.Range, "1,3,1")]
    public int PreviewGroupRows
    {
        get => _previewGroupRows;
        set
        {
            _previewGroupRows = Mathf.Clamp(value, 1, 3);
            if (VfxPreviewSupport.IsPreviewRun(this)) Replay();
        }
    }

    public override void _Ready()
    {
        if (VfxPreviewSupport.IsPreviewRun(this)) Replay();
    }

    public void SetGroups(IReadOnlyList<PerformRowGroup> groups)
    {
        foreach (var chord in _suspensions.Keys.ToArray())
        {
            if (!groups.Any(group => group.Group == chord))
                _suspensions.Remove(chord);
        }

        foreach (var group in groups)
        {
            if (group.Rows.Length == 0) continue;
            _suspensions.TryGetValue(group.Group, out var suspension);
            if (group.Released)
            {
                if (suspension != null) BeginRelease(suspension);
                continue;
            }

            if (suspension == null || suspension.Releasing)
            {
                suspension = new Suspension(group);
                _suspensions[group.Group] = suspension;
            }

            // 下方分组的槽位索引从底部开始，吊线始终从画面最上行垂下。
            suspension.Layout = group with { Rows = group.Rows.OrderBy(row => row.Rect.Position.Y).ToArray() };
            suspension.Height = ThreadHeight(suspension.Layout, groups);
        }

        SetProcess(true);
        QueueRedraw();
    }

    private static void BeginRelease(Suspension suspension)
    {
        if (suspension.Releasing) return;

        suspension.Releasing = true;
        suspension.Release = 0f;
        suspension.ReleaseElapsed = 0f;
        suspension.ReleaseDelay = RandomFloat(0f, ReleaseDelayMax);
        suspension.ReleaseDuration = RandomFloat(ReleaseDurationMin, ReleaseDurationMax);
        suspension.FirstStrandReleaseDelay = RandomFloat(0f, StrandReleaseDelayMax);
        suspension.SecondStrandReleaseDelay = RandomFloat(0f, StrandReleaseDelayMax);
    }

    private static float RandomFloat(float minimum, float maximum)
    {
        return (float)GD.RandRange(minimum, maximum);
    }

    private static float ThreadHeight(PerformRowGroup layout, IReadOnlyList<PerformRowGroup> groups)
    {
        var top = layout.Rows[0].Rect.Position.Y;
        var gap = float.PositiveInfinity;
        foreach (var other in groups)
        {
            if (other.Mirrored != layout.Mirrored || other.Group == layout.Group) continue;
            foreach (var row in other.Rows)
            {
                if (row.Rect.Position.Y < top)
                    gap = Mathf.Min(gap, top - row.Rect.End.Y);
            }
        }

        // 上一组回正时只移动几像素，按净空分档让其余提线保持静止。
        return gap switch
        {
            >= 152f => 138f,
            >= 95f => 78f,
            >= 52f => 40f,
            _ => 0f
        };
    }

    public void PlayShow()
    {
        _hiding = false;
        Visible = true;
        foreach (var suspension in _suspensions.Values)
            suspension.Hang = 0f;
        SetProcess(true);
    }

    public void PlayHide()
    {
        _hiding = true;
        foreach (var suspension in _suspensions.Values)
            BeginRelease(suspension);
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        var animating = false;
        foreach (var suspension in _suspensions.Values)
        {
            if (suspension.Releasing)
            {
                suspension.ReleaseElapsed += (float)delta;
                suspension.Release = ReleaseProgress(suspension, 0f);
                animating |= !IsReleaseComplete(suspension);
            }
            else
            {
                suspension.Hang = Mathf.Min(1f, suspension.Hang + (float)delta / HangDuration);
                animating |= suspension.Hang < 1f;
            }
        }

        QueueRedraw();
        if (animating) return;
        SetProcess(false);
        if (_hiding && VfxPreviewSupport.ShouldSelfFree(this))
            this.QueueFreeSafely();
    }

    public override void _Draw()
    {
        foreach (var suspension in _suspensions.Values)
        {
            if (IsReleaseComplete(suspension)) continue;
            DrawGroup(suspension);
        }
    }

    private static float ReleaseProgress(Suspension suspension, float strandDelay)
    {
        if (!suspension.Releasing || suspension.ReleaseDuration <= 0f) return 0f;

        return Mathf.Clamp(
            (suspension.ReleaseElapsed - suspension.ReleaseDelay - strandDelay) /
            suspension.ReleaseDuration, 0f, 1f);
    }

    private static float GetStrandRelease(Suspension suspension, Vector2 offset)
    {
        var delay = offset.X > 0f
            ? suspension.FirstStrandReleaseDelay
            : suspension.SecondStrandReleaseDelay;
        return ReleaseProgress(suspension, delay);
    }

    private static bool IsReleaseComplete(Suspension suspension)
    {
        return suspension.Releasing &&
               suspension.Release >= 1f &&
               GetStrandRelease(suspension, Vector2.Right) >= 1f &&
               GetStrandRelease(suspension, Vector2.Left) >= 1f;
    }

    private void DrawGroup(Suspension suspension)
    {
        var group = suspension.Layout;
        var hang = Mathf.SmoothStep(0f, 0.84f, suspension.Hang);
        var release = Mathf.Max(
            suspension.Release,
            Mathf.Max(
                GetStrandRelease(suspension, Vector2.Right),
                GetStrandRelease(suspension, Vector2.Left)));
        var tension = hang * (1f - Mathf.SmoothStep(0f, 0.84f, release));
        var opacity = hang * (1f - Mathf.SmoothStep(0.15f, 0.85f, release));
        var previousLeft = Vector2.Zero;
        var previousRight = Vector2.Zero;

        for (var index = 0; index < group.Rows.Length; index++)
        {
            var row = group.Rows[index];
            PerformRowShape.GetCorners(row.Rect, group.Mirrored, row.Tilt, _corners);
            if (VfxPreviewSupport.IsPreview(this))
                DrawColoredPolygon(_corners, new Color(PerformChordColors.ColorOf(group.Group), 0.6f));

            if (index == 0)
            {
                DrawPair(suspension, opacity);
            }
            else
            {
                // 行间只露出重合宽度内的短线，给长标题留出空间。
                var start = Mathf.Max(previousLeft.X, _corners[0].X) + 10f;
                var end = Mathf.Min(previousRight.X, _corners[1].X) - 10f;
                DrawLink(previousLeft, previousRight, start, tension, opacity);
                DrawLink(previousLeft, previousRight, end, tension, opacity);
            }

            previousLeft = _corners[3];
            previousRight = _corners[2];
        }
    }

    private void DrawPair(Suspension suspension, float opacity)
    {
        var height = suspension.Height;
        if (height == 0f)
        {
            // 满容量时上下组间距小于线长，改挂在侧边。
            DrawStrand(_corners[0].Lerp(_corners[3], 0.83f), new Vector2(-14f, -29f), suspension, opacity);
            DrawStrand(_corners[1].Lerp(_corners[2], 0.83f), new Vector2(14f, -29f), suspension, opacity);
            return;
        }

        var inset = (_corners[1] - _corners[0]).Normalized() * 9f;
        var slant = height * 0.085f;
        DrawStrand(_corners[0] + inset, new Vector2(slant, -height), suspension, opacity);
        DrawStrand(_corners[1] - inset, new Vector2(-slant, -height * 0.91f), suspension, opacity);
    }

    private void DrawStrand(Vector2 attach, Vector2 offset, Suspension suspension, float opacity)
    {
        var hangDelay = offset.X > 0f ? 0f : 0.12f;
        var extend = Mathf.SmoothStep(hangDelay, 0.86f + hangDelay, suspension.Hang);
        var retract = Mathf.SmoothStep(0f, 0.90f, GetStrandRelease(suspension, offset));
        var length = extend * (1f - retract);
        if (length <= 0.001f) return;

        var origin = attach + offset;
        var tip = origin.Lerp(attach, length);
        // 线头松脱时才有横向回弹，绷紧后保持直线。
        var bend = Mathf.Sign(offset.X) * Mathf.Sin(retract * Mathf.Pi) * Mathf.Abs(offset.Y) * 0.065f;
        for (var index = 0; index < _strand.Length; index++)
        {
            var t = index / (float)(_strand.Length - 1);
            var wave = t * t * Mathf.Sin(t * Mathf.Tau + retract * Mathf.Pi);
            _strand[index] = origin.Lerp(tip, t) + Vector2.Right * (wave * bend);
        }

        DrawThread(Shadow, opacity * 0.66f, 2.1f);
        DrawThread(Silk, opacity, 0.65f);
    }

    private void DrawThread(Color color, float opacity, float width)
    {
        for (var index = 0; index < _colors.Length; index++)
        {
            var t = index / (float)(_colors.Length - 1);
            _colors[index] = new Color(color, opacity * t * t);
        }
        DrawPolylineColors(_strand, _colors, width, true);
    }

    private void DrawLink(Vector2 left, Vector2 right, float x, float tension, float opacity)
    {
        var from = left.Lerp(right, Mathf.InverseLerp(left.X, right.X, x));
        var to = _corners[0].Lerp(_corners[1], Mathf.InverseLerp(_corners[0].X, _corners[1].X, x));
        var tip = from.Lerp(to, tension);
        DrawLine(from, tip, new Color(Shadow, opacity * 0.66f), 2.1f, true);
        DrawLine(from, tip, new Color(Silk, opacity * 0.7f), 0.65f, true);
    }

    public void Replay()
    {
        VfxPreviewSupport.CenterForPreview(this);
        _previewTween?.Kill();
        _suspensions.Clear();
        SetGroups(BuildPreviewGroups(_previewGroupRows));
        PlayShow();
        _previewTween = CreateTween();
        _previewTween.TweenInterval(1.6);
        _previewTween.TweenCallback(Callable.From(PlayHide));
        if (LoopPreview && VfxPreviewSupport.IsPreviewRun(this))
        {
            _previewTween.TweenInterval(0.8);
            _previewTween.TweenCallback(Callable.From(Replay));
        }
    }

    internal static PerformRowGroup[] BuildPreviewGroups(int rowCount)
    {
        var groups = new List<PerformRowGroup>();
        foreach (var (chord, baseSlot, mirrored, bottom) in new[]
                 {
                     (PerformChord.C, 1, false, false), (PerformChord.D, 4, false, true),
                     (PerformChord.F, 7, true, false), (PerformChord.G, 10, true, true)
                 })
        {
            var rows = new PerformRow[rowCount];
            for (var index = 0; index < rowCount; index++)
            {
                var slotIndex = baseSlot + index;
                var centerY = (118f - index * 49f) * (bottom ? 1f : -1f);
                var point = new Vector2(mirrored ? 170f : -282f, centerY - 17.5f);
                point += PerformHangStyle.Offset(slotIndex, mirrored);
                rows[index] = new PerformRow(new Rect2(point, new Vector2(112f, 35f)),
                    PerformHangStyle.TiltRadians(slotIndex));
            }

            groups.Add(new PerformRowGroup(chord, rows, mirrored));
        }

        return groups.ToArray();
    }
}
