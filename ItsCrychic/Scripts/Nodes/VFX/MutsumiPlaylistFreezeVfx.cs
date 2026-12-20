using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Utils.Infos;
using BangDreamInSpire.Scripts.Utils;
using Godot;
using ItsCrychic.Scripts.Utils;
using MegaCrit.Sts2.Core.Helpers;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>歌单冻结提线效果。控制横木在列外侧悬起，每行由独立吊线固定，行旋转由
/// NPerformArea 负责。几何统一使用 ItemContainer 局部坐标与斜切四边形，
/// 提线层级低于分组激活角标。</summary>
[Tool]
public partial class MutsumiPlaylistFreezeVfx : Node2D, IPerformAreaFreezeVisual
{
    public const string NodeName = "PlaylistFreezeVfx";

    public Node2D View => this;

    private const float FadeInDuration = 0.25f;
    private const float FadeOutDuration = 0.30f;

    /// <summary>冻结事件总长，覆盖控制横木落下、逐行挂线与封印冷光。</summary>
    private const float ShowEventDuration = 0.58f;

    /// <summary>控制横木落到歌单上方的时长。</summary>
    private const float DropDuration = 0.16f;

    /// <summary>逐行吊线开始出现的时刻、间隔与单行时长。</summary>
    private const float HookStart = 0.12f;

    private const float HookStagger = 0.035f;

    private const float HookDuration = 0.12f;

    /// <summary>封印冷光自上而下扫过两列的起止时刻。</summary>
    private const float SweepStart = 0.38f;

    private const float SweepDuration = 0.18f;

    private const float WireAlpha = 0.90f;
    private const float TieAlpha = 0.78f;
    private const float KnotAlpha = 0.75f;
    private const float RimAlpha = 0.18f;
    private const float FilmAlpha = 0.24f;
    private const float WireWidth = 2.6f;
    private const float TieWidth = 1.8f;
    private const float KnotSize = 5f;
    private const float BreathPeriod = 1.8f;

    /// <summary>控制横木与列外缘的关系，保证吊线从歌单外侧斜入。</summary>
    private const float BarWidth = 78f;

    private const float BarHeight = 7f;

    private const float BarAboveTop = 38f;

    /// <summary>控制横木上方的悬挂线长度。</summary>
    private const float ControllerTether = 46f;

    /// <summary>控制横木相对列外缘的偏移，需避开标题色带。</summary>
    private const float ControllerOffset = 20f;

    private const float TieInset = 3.5f;

    /// <summary>下滑高光的长度与周期。</summary>
    private const float ShimmerLength = 40f;

    private const float ShimmerPeriod = 2.6f;

    /// <summary>行覆膜上那条斜向冰面高光的周期与强度。</summary>
    private const float GlintPeriod = 3.2f;

    private const float GlintAlpha = 0.22f;

    private static readonly Color WireColor = new("#ded8f6");
    private static readonly Color TieColor = new("#f2eeff");
    private static readonly Color KnotColor = new("#efeaff");
    private static readonly Color FilmColor = new("#7e8fc5");
    private static readonly Color BarColor = new("#2A2140");
    private static readonly Color SealColor = new("#e8e3ff");

    /// <summary>暗色描边保证浅色背景上的轮廓可读。</summary>
    private static readonly Color CordShadowColor = new("#0a0812");

    private PerformRowGroup[] _groups = [];
    private float _fade;
    private float _time;

    /// <summary>冻结事件进度（秒）：驱动垂线、逐行挂上与冷光扫过，播完停在末值。</summary>
    private float _showTime = ShowEventDuration;

    private Tween? _fadeTween;
    private bool _previewRows;
    private bool _hiding;
    private int _previewGroupRows = 3;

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

    [Export]
    public bool LoopPreview { get; set; } = true;

    /// <summary>预览每组行数，用于检查不同容量下的挂点。</summary>
    [Export(PropertyHint.Range, "1,3,1")]
    public int PreviewGroupRows
    {
        get => _previewGroupRows;
        set
        {
            _previewGroupRows = Mathf.Clamp(value, 1, 3);
            if (!VfxPreviewSupport.IsPreviewRun(this)) return;
            _groups = [];
            Replay();
        }
    }

    public override void _Ready()
    {
        // 仅 F6 / 舞台预览自播；游戏内等待真实布局，避免假布局闪帧。
        if (VfxPreviewSupport.IsPreviewRun(this) || VfxPreviewSupport.IsStudioPreview(this))
        {
            Replay();
        }
    }

    public override void _Process(double delta)
    {
        if (_groups.Length == 0)
        {
            return;
        }

        _time += (float)delta;
        if (_showTime < ShowEventDuration)
            _showTime = Mathf.Min(_showTime + (float)delta, ShowEventDuration);
        QueueRedraw();
    }

    /// <summary>接收 NPerformArea 的分组行布局。</summary>
    public void SetGroups(IReadOnlyList<PerformRowGroup> groups)
    {
        _groups = groups.ToArray();
        _previewRows = false;
        QueueRedraw();
    }

    public void PlayShow()
    {
        _hiding = false;
        Visible = true;
        _fadeTween?.Kill();
        // 事件从头播：垂线 → 逐行挂上 → 冷光扫过。淡入只做整体亮度兜底。
        _showTime = 0f;
        _fadeTween = CreateTween();
        _fadeTween.TweenMethod(Callable.From<float>(value =>
        {
            _fade = value;
            QueueRedraw();
        }), 0f, 1f, FadeInDuration);
    }

    public void PlayHide()
    {
        if (_hiding) return;

        _hiding = true;
        _fadeTween?.Kill();
        _fadeTween = CreateTween();
        _fadeTween.TweenMethod(Callable.From<float>(value =>
        {
            _fade = 1f - value;
            QueueRedraw();
        }), 0f, 1f, FadeOutDuration);
        _fadeTween.TweenCallback(Callable.From(() =>
        {
            if (VfxPreviewSupport.IsPreviewRun(this) || LoopPreview && VfxPreviewSupport.IsPreview(this))
            {
                Visible = false;
                _hiding = false;
                return;
            }

            this.QueueFreeSafely();
        }));
    }

    public void Replay()
    {
        if (_groups.Length == 0)
        {
            _groups = BuildPreviewGroups(_previewGroupRows);
            _previewRows = true;
        }

        _fade = 0f;
        _hiding = false;
        _showTime = 0f;
        Visible = true;
        VfxPreviewSupport.CenterForPreview(this);
        PlayShow();
    }

    public override void _Draw()
    {
        if (_groups.Length == 0)
        {
            return;
        }

        var breath = 0.5f + 0.5f * Mathf.Sin(_time * Mathf.Tau / BreathPeriod);

        // 预览行与游戏内节点层级保持一致。
        if (_previewRows)
        {
            DrawPreviewRowPlaceholders();
        }

        DrawColumn(mirrored: false, shimmerPhase: 0f, breath);
        DrawColumn(mirrored: true, shimmerPhase: 0.5f, breath);
    }

    /// <summary>绘制单列封印、控制横木与逐行吊线。</summary>
    private void DrawColumn(bool mirrored, float shimmerPhase, float breath)
    {
        var hasRows = false;
        var top = float.MaxValue;
        var outer = mirrored ? float.MinValue : float.MaxValue;
        _columnRows.Clear();

        foreach (var group in _groups)
        {
            if (group.Mirrored != mirrored) continue;
            foreach (var row in group.Rows)
            {
                _columnRows.Add(row);
                var rect = row.Rect;
                if (!hasRows)
                {
                    top = rect.Position.Y;
                    outer = OuterEdgeX(rect, mirrored);
                    hasRows = true;
                    continue;
                }

                top = Mathf.Min(top, rect.Position.Y);
                // 行宽不一，提线取同列最外缘。
                outer = mirrored
                    ? Mathf.Max(outer, OuterEdgeX(rect, mirrored))
                    : Mathf.Min(outer, OuterEdgeX(rect, mirrored));
            }
        }

        if (!hasRows) return;

        var controllerX = mirrored ? outer + ControllerOffset : outer - ControllerOffset;
        var barY = top - BarAboveTop;
        var alpha = Mathf.Lerp(0.88f, 1f, breath);

        var drop = EaseOutCubic(Mathf.Clamp(_showTime / DropDuration, 0f, 1f));
        var sweep = Mathf.Clamp((_showTime - SweepStart) / SweepDuration, 0f, 1f);

        for (var order = 0; order < _columnRows.Count; order++)
        {
            var hook = Mathf.Clamp((_showTime - HookStart - order * HookStagger) / HookDuration, 0f, 1f);
            DrawRowFilm(_columnRows[order], mirrored, alpha, hook, sweep);
        }

        DrawController(controllerX, barY, alpha, shimmerPhase, drop);

        for (var order = 0; order < _columnRows.Count; order++)
        {
            var hook = Mathf.Clamp((_showTime - HookStart - order * HookStagger) / HookDuration, 0f, 1f);
            DrawRowTie(_columnRows[order], mirrored, controllerX, barY, alpha, drop, hook, order,
                _columnRows.Count);
        }
    }

    private static float OuterEdgeX(Rect2 row, bool mirrored)
    {
        return mirrored ? row.End.X : row.Position.X;
    }

    /// <summary>绘制斜切覆膜、顶边冷光与斜向冰面高光；hook 是本行的挂上进度。</summary>
    private void DrawRowFilm(PerformRow row, bool mirrored, float breathScale, float hook, float sweep)
    {
        // 挂上瞬间「顿」一下：下沉 3px 再回弹 2px，读成被线拽住。
        var tug = Mathf.Sin(hook * Mathf.Pi) * 3f;
        var rect = row.Rect;
        rect = new Rect2(rect.Position + new Vector2(0f, tug), rect.Size);

        PerformRowShape.Fill(this, rect, mirrored, row.Tilt,
            new Color(FilmColor, FilmAlpha * _fade * breathScale * hook), _quadBuffer);

        PerformRowShape.GetTopEdge(rect, mirrored, row.Tilt, out var from, out var to);
        DrawLineGlow(from, to, TieColor, 1f, RimAlpha * _fade * breathScale * hook);

        // 斜向冰面高光：一条沿行方向滑过的冷光带，让覆膜读成「冻住」而不是一层灰。
        var glint = Mathf.PosMod(_time / GlintPeriod + row.Rect.Position.X * 0.004f, 1f);
        var glintAlpha = GlintAlpha * _fade * breathScale * hook * Mathf.Sin(glint * Mathf.Pi);
        if (glintAlpha > 0.001f)
        {
            var center = Mathf.Lerp(from.X, to.X, glint);
            var half = 14f;
            var x0 = Mathf.Clamp(center - half, from.X, to.X);
            var x1 = Mathf.Clamp(center + half, from.X, to.X);
            if (x1 - x0 > 1f)
                DrawLineGlow(new Vector2(x0, from.Y), new Vector2(x1, to.Y), TieColor, 2.4f, glintAlpha);
        }

        // 冷光扫过：事件里自上而下的一道亮带，扫过之后覆膜留在常驻值。
        if (sweep is > 0f and < 1f)
        {
            var sweepY = Mathf.Lerp(rect.Position.Y - 6f, rect.End.Y + 6f, sweep);
            var band = 1f - Mathf.Clamp(Mathf.Abs(sweepY - rect.GetCenter().Y) / (rect.Size.Y * 0.9f), 0f, 1f);
            if (band > 0.01f)
                PerformRowShape.Fill(this, rect, mirrored, row.Tilt,
                    new Color(TieColor, 0.34f * band * _fade), _quadBuffer);
        }

        DrawDisabledSeal(row, mirrored, breathScale * hook);
    }

    /// <summary>每行保留一枚冷色禁用印记，让歌单 UI 直接读出已封存。</summary>
    private void DrawDisabledSeal(PerformRow row, bool mirrored, float alpha)
    {
        if (alpha <= 0.001f) return;

        PerformRowShape.GetCorners(row.Rect, mirrored, row.Tilt, _quadBuffer);
        var center = (_quadBuffer[0] + _quadBuffer[1] + _quadBuffer[2] + _quadBuffer[3]) * 0.25f;
        var innerDirection = mirrored
            ? (_quadBuffer[0] - _quadBuffer[1]).Normalized()
            : (_quadBuffer[1] - _quadBuffer[0]).Normalized();
        var sealCenter = center + innerDirection * Mathf.Min(22f, row.Rect.Size.X * 0.18f);
        var normal = innerDirection.Rotated(Mathf.Pi * 0.5f);
        var radius = 8.5f;
        var pulse = 0.92f + 0.08f * Mathf.Sin(_time * Mathf.Tau / BreathPeriod);
        var sealAlpha = alpha * pulse;

        DrawCircle(sealCenter, radius + 2.5f, new Color(CordShadowColor, sealAlpha * 0.72f));
        DrawCircle(sealCenter, radius, new Color(BarColor, sealAlpha * 0.95f));
        DrawArc(sealCenter, radius, 0f, Mathf.Tau, 16,
            new Color(SealColor, sealAlpha), 1.5f, true);

        var diagonalA = (innerDirection + normal).Normalized() * 4.5f;
        var diagonalB = (innerDirection - normal).Normalized() * 4.5f;
        DrawLineGlow(sealCenter - diagonalA, sealCenter + diagonalA,
            SealColor, 1.5f, sealAlpha * 0.95f, cord: true);
        DrawLineGlow(sealCenter - diagonalB, sealCenter + diagonalB,
            SealColor, 1.5f, sealAlpha * 0.95f, cord: true);
    }

    /// <summary>控制横木与悬挂线是整列的共同来源，行吊线保持独立。</summary>
    private void DrawController(float x, float barY, float breath, float shimmerPhase, float drop)
    {
        var alpha = WireAlpha * _fade * breath;
        if (alpha <= 0.001f) return;

        var landedBarY = Mathf.Lerp(barY - 96f, barY, drop);
        var tetherTop = landedBarY - ControllerTether;

        DrawLineGlow(new Vector2(x, tetherTop), new Vector2(x, landedBarY),
            WireColor, WireWidth, alpha * drop, cord: true);
        DrawKnot(x, landedBarY, KnotAlpha * _fade * breath * drop);
        DrawBar(x, landedBarY, alpha * drop);

        var progress = Mathf.PosMod(_time / ShimmerPeriod + shimmerPhase, 1f);
        var shimmerAlpha = alpha * 0.30f * Mathf.Sin(progress * Mathf.Pi);
        if (shimmerAlpha <= 0.001f) return;

        var mid = Mathf.Lerp(tetherTop, landedBarY, progress);
        var half = ShimmerLength * 0.5f;
        DrawLineGlow(new Vector2(x, mid - half), new Vector2(x, mid + half),
            TieColor, WireWidth * 1.8f, shimmerAlpha);
    }

    /// <summary>控制横木的暗底与亮边让吊线有明确的共同支点。</summary>
    private void DrawBar(float x, float y, float alpha)
    {
        if (alpha <= 0.001f) return;

        var half = new Vector2(BarWidth * 0.5f, BarHeight * 0.5f);
        var rect = new Rect2(new Vector2(x, y) - half, half * 2f);
        DrawRect(rect, new Color(BarColor, Mathf.Min(1f, alpha * 1.1f)));
        DrawRect(rect, new Color(TieColor, alpha * 0.85f), false, 1.4f);
        // 上缘受光：横木有厚度才读成木条而不是色块。
        DrawLine(new Vector2(rect.Position.X, rect.Position.Y + 0.7f),
            new Vector2(rect.End.X, rect.Position.Y + 0.7f),
            new Color(TieColor, alpha * 0.9f), 1.2f, true);
        DrawCircle(new Vector2(x - BarWidth * 0.36f, y + BarHeight * 0.5f), 2.7f,
            new Color(TieColor, alpha * 0.9f));
        DrawCircle(new Vector2(x + BarWidth * 0.36f, y + BarHeight * 0.5f), 2.7f,
            new Color(TieColor, alpha * 0.9f));
    }

    /// <summary>每行单独接到控制横木，避免整列读成一根侧边框。</summary>
    private void DrawRowTie(PerformRow row, bool mirrored, float controllerX, float barY, float breath,
        float drop, float hook, int order, int rowCount)
    {
        if (hook <= 0f) return;

        var rect = row.Rect;
        var shift = PerformRowShape.TopShift(rect);
        var top = rect.Position.Y;
        var hookPoint = new Vector2(
            mirrored ? rect.End.X - shift - TieInset : rect.Position.X + shift + TieInset, top + 1f);

        var angle = PerformRowShape.VisualTilt(row.Tilt, mirrored);
        if (Mathf.Abs(angle) > 0.0001f)
        {
            var pivot = PerformRowShape.HangPivot(rect, mirrored);
            hookPoint = pivot + (hookPoint - pivot).Rotated(angle);
        }

        var attachment = GetBarAttachment(controllerX, mirrored, order, rowCount);
        var anchor = new Vector2(attachment, barY + BarHeight * 0.5f);
        var tip = anchor.Lerp(hookPoint, EaseOutCubic(hook));
        var alpha = TieAlpha * _fade * breath * drop;
        DrawLineGlow(anchor, tip, TieColor, TieWidth, alpha, cord: true);

        var flash = 1f - Mathf.Clamp((hook - 0.7f) / 0.3f, 0f, 1f);
        DrawKnot(tip.X, tip.Y, KnotAlpha * _fade * breath * hook, flash);
    }

    private static float GetBarAttachment(float controllerX, bool mirrored, int order, int rowCount)
    {
        if (rowCount <= 1) return controllerX;

        var normalized = order / (float)(rowCount - 1);
        if (mirrored) normalized = 1f - normalized;
        return controllerX + Mathf.Lerp(-BarWidth * 0.34f, BarWidth * 0.34f, normalized);
    }

    /// <summary>静态发光参数，避免逐帧分配。</summary>
    private static readonly (float Factor, float Scale)[] GlowPasses =
    [
        (4.0f, 0.10f), (2.2f, 0.18f), (1.0f, 1.0f)
    ];

    private readonly Vector2[] _segmentBuffer = new Vector2[2];
    private readonly Vector2[] _quadBuffer = new Vector2[4];
    private readonly Vector2[] _outlineBuffer = new Vector2[5];
    private readonly List<PerformRow> _columnRows = [];

    /// <summary>绘制发光线；cord 表示需要暗色底边。</summary>
    private void DrawLineGlow(Vector2 from, Vector2 to, Color color, float width, float alpha, bool cord = false)
    {
        if (alpha <= 0.001f) return;
        _segmentBuffer[0] = from;
        _segmentBuffer[1] = to;
        if (cord)
        {
            DrawPolyline(_segmentBuffer, new Color(CordShadowColor, alpha * 0.55f), width * 2.4f, true);
        }

        DrawLineGlowPasses(_segmentBuffer, color, width, alpha);
    }

    private void DrawLineGlowPasses(Vector2[] points, Color color, float width, float alpha)
    {
        foreach (var (factor, scale) in GlowPasses)
        {
            DrawPolyline(points, new Color(color, Mathf.Min(1f, alpha * scale)), width * factor, true);
        }
    }

    /// <summary>绘制环结，避免实心菱形被读成箭头；flash 是挂上瞬间的冷白闪光。</summary>
    private void DrawKnot(float x, float y, float alpha, float flash = 0f)
    {
        if (alpha <= 0.001f) return;

        var center = new Vector2(x, y);
        var color = new Color(KnotColor, Mathf.Min(1f, alpha * 1.15f));
        DrawArc(center, KnotSize, 0f, Mathf.Tau, 16, color, 1.6f, true);
        DrawCircle(center, KnotSize * 0.34f, new Color(KnotColor, alpha * 0.9f));

        if (flash > 0.01f)
            DrawCircle(center, KnotSize + 6f * flash, new Color(TieColor, 0.55f * flash * alpha));
    }

    /// <summary>按 NPerformArea 几何生成预览行；布局变化时需同步。</summary>
    private static PerformRowGroup[] BuildPreviewGroups(int rowCount)
    {
        const float itemWidth = 112f;   // NPerformItem.MinimumItemWidth 160 × ItemScale 0.7
        const float itemHeight = 35f;   // NPerformItem.ItemHeight 50 × ItemScale 0.7
        const float rowStep = 49f;      // NPerformArea.ItemSpacing 70 × ItemScale 0.7
        const float columnGap = 10f;    // NPerformArea.SlotHitboxGap
        const float hitboxInset = 32f;  // GetItemPosition 里命中框顶/底的内收量（槽位原点在行高一半处）
        const float halfHitWidth = 160f;
        const float halfHitHeight = 150f;

        var groups = new List<PerformRowGroup>();
        var left = -halfHitWidth - columnGap - itemWidth;
        var right = halfHitWidth + columnGap;
        var topY = -halfHitHeight + hitboxInset - itemHeight / 2f;
        var bottomY = halfHitHeight - hitboxInset - itemHeight / 2f;

        foreach (var (chord, baseSlot, x, startY, step, mirrored) in
                 new (PerformChord, int, float, float, float, bool)[]
                 {
                     (PerformChord.C, 1, left, topY, rowStep, false),
                     (PerformChord.D, 4, left, bottomY, -rowStep, false),
                     (PerformChord.F, 7, right, topY, rowStep, true),
                     (PerformChord.G, 10, right, bottomY, -rowStep, true)
                 })
        {
            var rows = new PerformRow[rowCount];
            for (var i = 0; i < rowCount; i++)
            {
                // 预览与游戏内共用 PerformHangStyle。
                var slotIndex = baseSlot + i;
                var offset = PerformHangStyle.Offset(slotIndex, mirrored);
                rows[i] = new PerformRow(
                    new Rect2(x + offset.X, startY + step * i + offset.Y, itemWidth, itemHeight),
                    PerformHangStyle.TiltRadians(slotIndex));
            }

            groups.Add(new PerformRowGroup(chord, rows, mirrored));
        }

        return groups.ToArray();
    }

    /// <summary>绘制预览用斜切行。</summary>
    private void DrawPreviewRowPlaceholders()
    {
        foreach (var group in _groups)
        {
            var color = PerformChordColors.ColorOf(group.Group);
            foreach (var row in group.Rows)
            {
                PerformRowShape.Fill(this, row.Rect, group.Mirrored, row.Tilt,
                    new Color(color, 0.18f * _fade), _quadBuffer);
                PerformRowShape.Outline(this, row.Rect, group.Mirrored, row.Tilt,
                    new Color(color, 0.75f * _fade), 1.5f, _outlineBuffer);
            }
        }
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);
}
