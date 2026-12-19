using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Utils.Infos;
using BangDreamInSpire.Scripts.Utils;
using Godot;
using ItsCrychic.Scripts.Utils;
using MegaCrit.Sts2.Core.Helpers;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>歌单冻结提线效果。每列共用外侧提线以避开行与角色，行旋转由
/// NPerformArea 负责。几何统一使用 ItemContainer 局部坐标与斜切四边形，
/// 提线层级低于分组激活角标。</summary>
[Tool]
public partial class MutsumiPlaylistFreezeVfx : Node2D, IPerformAreaFreezeVisual
{
    public const string NodeName = "PlaylistFreezeVfx";

    public Node2D View => this;

    private const float FadeInDuration = 0.25f;
    private const float FadeOutDuration = 0.30f;

    /// <summary>冻结事件总长：垂线 → 逐行挂上 → 冷光扫过，之后转入常驻。</summary>
    private const float ShowEventDuration = 0.50f;

    /// <summary>提线板与提线自上而下垂下的时长。</summary>
    private const float DropDuration = 0.12f;

    /// <summary>吊线开始挂上的时刻、逐行间隔与单行挂上时长。</summary>
    private const float HookStart = 0.10f;

    private const float HookStagger = 0.03f;

    private const float HookDuration = 0.10f;

    /// <summary>冷光带自上而下扫过两列的起止时刻。</summary>
    private const float SweepStart = 0.30f;

    private const float SweepDuration = 0.20f;

    private const float WireAlpha = 0.85f;
    private const float TieAlpha = 0.70f;
    private const float KnotAlpha = 0.75f;
    private const float RimAlpha = 0.12f;
    private const float FilmAlpha = 0.16f;
    private const float WireWidth = 2.6f;
    private const float TieWidth = 1.8f;
    private const float KnotSize = 5f;
    private const float BreathPeriod = 1.8f;

    /// <summary>提线板：每根提线顶端一块横木，让提线「从上面垂下来」而不是凭空一条光。</summary>
    private const float BarWidth = 64f;

    private const float BarHeight = 7f;

    private const float BarAboveTop = 40f;

    /// <summary>提线板上方留一小段线头，不再渐隐到画外。</summary>
    private const float WireStubAbove = 18f;

    /// <summary>提线下端收尾。</summary>
    private const float WireFadeBelow = 14f;

    /// <summary>提线与列外缘的间距，需避开标题色带。</summary>
    private const float WireOffset = 18f;

    private const float TieInset = 3.5f;

    private const float TieDrop = 11f;

    /// <summary>下滑高光的长度与周期。</summary>
    private const float ShimmerLength = 40f;

    private const float ShimmerPeriod = 2.6f;

    /// <summary>行覆膜上那条斜向冰面高光的周期与强度。</summary>
    private const float GlintPeriod = 3.2f;

    private const float GlintAlpha = 0.22f;

    private static readonly Color WireColor = new("#ded8f6");
    private static readonly Color TieColor = new("#f2eeff");
    private static readonly Color KnotColor = new("#efeaff");
    private static readonly Color FilmColor = new("#b9a6ff");
    private static readonly Color BarColor = new("#2A2140");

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

    /// <summary>绘制单列覆膜、提线与吊线。</summary>
    private void DrawColumn(bool mirrored, float shimmerPhase, float breath)
    {
        var hasRows = false;
        var top = float.MaxValue;
        var bottom = float.MinValue;
        var outer = mirrored ? float.MinValue : float.MaxValue;

        foreach (var group in _groups)
        {
            if (group.Mirrored != mirrored) continue;
            foreach (var row in group.Rows)
            {
                var rect = row.Rect;
                if (!hasRows)
                {
                    top = rect.Position.Y;
                    bottom = rect.End.Y;
                    outer = OuterEdgeX(rect, mirrored);
                    hasRows = true;
                    continue;
                }

                top = Mathf.Min(top, rect.Position.Y);
                bottom = Mathf.Max(bottom, rect.End.Y);
                // 行宽不一，提线取同列最外缘。
                outer = mirrored
                    ? Mathf.Max(outer, OuterEdgeX(rect, mirrored))
                    : Mathf.Min(outer, OuterEdgeX(rect, mirrored));
            }
        }

        if (!hasRows) return;

        var wireX = mirrored ? outer + WireOffset : outer - WireOffset;
        var alpha = Mathf.Lerp(0.88f, 1f, breath);

        // 事件进度：垂线 → 逐行挂上 → 冷光扫过。播完后三个量都停在末值。
        var drop = EaseOutCubic(Mathf.Clamp(_showTime / DropDuration, 0f, 1f));
        var sweep = Mathf.Clamp((_showTime - SweepStart) / SweepDuration, 0f, 1f);

        var order = 0;
        foreach (var group in _groups)
        {
            if (group.Mirrored != mirrored) continue;
            foreach (var row in group.Rows)
            {
                var hook = Mathf.Clamp((_showTime - HookStart - order * HookStagger) / HookDuration, 0f, 1f);
                DrawRowFilm(row, mirrored, alpha, hook, sweep);
                order++;
            }
        }

        DrawWire(wireX, top, bottom, alpha, shimmerPhase, drop);

        order = 0;
        foreach (var group in _groups)
        {
            if (group.Mirrored != mirrored) continue;
            foreach (var row in group.Rows)
            {
                var hook = Mathf.Clamp((_showTime - HookStart - order * HookStagger) / HookDuration, 0f, 1f);
                DrawRowTie(row, mirrored, wireX, alpha, hook);
                order++;
            }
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
    }

    /// <summary>绘制提线板、自上而下的提线与下滑高光；drop 是垂下进度。</summary>
    private void DrawWire(float x, float top, float bottom, float breath, float shimmerPhase, float drop)
    {
        var alpha = WireAlpha * _fade * breath;
        if (alpha <= 0.001f) return;

        var barY = top - BarAboveTop;
        // 垂线：从提线板位置自上而下落到最终高度。
        var landedBarY = Mathf.Lerp(barY - 120f, barY, drop);

        DrawLineGlow(new Vector2(x, landedBarY - WireStubAbove), new Vector2(x, landedBarY),
            WireColor, WireWidth, alpha * drop, cord: true);
        DrawLineGlow(new Vector2(x, landedBarY), new Vector2(x, bottom), WireColor, WireWidth, alpha, cord: true);

        const int tailSteps = 2;
        for (var i = 0; i < tailSteps; i++)
        {
            var t0 = i / (float)tailSteps;
            var t1 = (i + 1) / (float)tailSteps;
            DrawLineGlow(
                new Vector2(x, Mathf.Lerp(bottom, bottom + WireFadeBelow, t0)),
                new Vector2(x, Mathf.Lerp(bottom, bottom + WireFadeBelow, t1)),
                WireColor, WireWidth, alpha * Mathf.Lerp(0.55f, 0.05f, t1), cord: true);
        }

        DrawBar(x, landedBarY, alpha * drop);

        var progress = Mathf.PosMod(_time / ShimmerPeriod + shimmerPhase, 1f);
        var shimmerAlpha = alpha * 0.30f * Mathf.Sin(progress * Mathf.Pi);
        if (shimmerAlpha <= 0.001f) return;

        var mid = Mathf.Lerp(barY, bottom + WireFadeBelow, progress);
        var half = ShimmerLength * 0.5f;
        DrawLineGlow(new Vector2(x, mid - half), new Vector2(x, mid + half),
            TieColor, WireWidth * 1.8f, shimmerAlpha);
    }

    /// <summary>提线板：深紫横木 + 冷白亮边，给提线一个来处。</summary>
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
    }

    /// <summary>绘制斜向吊线与环结，钩点跟随斜切顶边；hook 是本行挂上进度。</summary>
    private void DrawRowTie(PerformRow row, bool mirrored, float wireX, float breath, float hook)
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

        // 吊线从提线往钩点长过去：挂上是一个动作，不是一起出现。
        var anchor = new Vector2(wireX, hookPoint.Y - TieDrop);
        var tip = anchor.Lerp(hookPoint, EaseOutCubic(hook));
        var alpha = TieAlpha * _fade * breath;
        DrawLineGlow(anchor, tip, TieColor, TieWidth, alpha, cord: true);

        // 挂上的那一下闪一次冷白。
        var flash = 1f - Mathf.Clamp((hook - 0.7f) / 0.3f, 0f, 1f);
        DrawKnot(tip.X, tip.Y, KnotAlpha * _fade * breath * hook, flash);
    }

    /// <summary>静态发光参数，避免逐帧分配。</summary>
    private static readonly (float Factor, float Scale)[] GlowPasses =
    [
        (4.0f, 0.10f), (2.2f, 0.18f), (1.0f, 1.0f)
    ];

    private readonly Vector2[] _segmentBuffer = new Vector2[2];
    private readonly Vector2[] _quadBuffer = new Vector2[4];
    private readonly Vector2[] _outlineBuffer = new Vector2[5];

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
