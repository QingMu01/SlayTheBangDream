using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Utils.Infos;
using BangDreamInSpire.Scripts.Utils;
using Godot;
using ItsCrychic.Scripts.Utils;
using MegaCrit.Sts2.Core.Helpers;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>分组激活时点亮行并连接角色；一次性动画 0.40s，
/// 常驻层持续到解冻或战斗结束。</summary>
[Tool]
public partial class MutsumiGroupActivationVfx : Node2D, IPerformAreaActivationVisual
{
    public const string NodeName = "GroupActivationVfx";

    public Node2D View => this;

    public float OneShotLifeTime => OneShotLifeTimeSeconds;

    public const float OneShotLifeTimeSeconds = 0.40f;

    private const float LifeTime = OneShotLifeTimeSeconds;
    private const float RowsLitDuration = 0.12f;
    private const float RingDuration = 0.128f;
    private const float FlareDuration = 0.12f;

    /// <summary>亮斑沿提线从命中框中心拨到分组的时长与到达后的余振时长。</summary>
    private const float FlickDuration = 0.12f;

    private const float FlickRingDuration = 0.20f;

    private const float FlickRingAmplitude = 3f;

    /// <summary>亮斑与闪光尺寸（px）。</summary>
    private const float FlickSize = 14f;

    private const float FlareStartSize = 90f;

    private const float FlareEndSize = 130f;

    /// <summary>常驻层：提线 2.6px α0.7，行填充 α0.28 + 描边 3px α0.95。</summary>
    private const float ThreadAlpha = 0.70f;

    private const float ThreadWidth = 2.6f;

    private const float RowsFillAlpha = 0.28f;

    private const float RowsOutlineAlpha = 0.95f;

    private const float RowsOutlineWidth = 3f;

    private const float BreathPeriod = 1.8f;
    private const float RingStartSize = 62f;
    private const float RingEndSize = 104f;

    private readonly Dictionary<PerformChord, PerformActivationGroup> _active = [];
    private PerformActivationGroup? _shot;
    private float _shotElapsed;
    /// <summary>静态发光参数，避免逐帧分配。</summary>
    private static readonly (float Width, float Scale)[] GlowPasses =
    [
        (8f, 0.10f), (4f, 0.20f), (2f, 1f)
    ];

    private readonly Vector2[] _threadBuffer = new Vector2[3];
    private readonly Vector2[] _quadBuffer = new Vector2[4];
    private readonly Vector2[] _outlineBuffer = new Vector2[5];

    private float _time;
    private Texture2D? _ringTexture;
    private Texture2D? _flareTexture;
    private bool _previewRows;

    /// <summary>常驻描边与提线统一冷白：和弦色只进填充，C / F / G 靠位置 + 填充区分。</summary>
    private static readonly Color NeutralRimColor = new("#ded8f6");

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

    public override void _Ready()
    {
        _ringTexture = BangDreamPreloadManager.GetTexture2D(
            "res://ItsCrychic/images/vfx/whiteRing.png");
        _flareTexture = BangDreamPreloadManager.GetTexture2D(
            "res://images/vfx/common/common_clean_flare_1.png");

        if (VfxPreviewSupport.IsPreviewRun(this) || VfxPreviewSupport.IsStudioPreview(this))
        {
            Replay();
        }
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;

        if (_shot.HasValue)
        {
            _shotElapsed += (float)delta;
            if (_shotElapsed >= LifeTime)
            {
                _shot = null;
            }
        }

        if (_previewRows && _previewCycleTimer >= 0f)
        {
            _previewCycleTimer += (float)delta;
            if (_previewCycleTimer >= 2.0f)
            {
                _previewCycleTimer = 0f;
                var states = BuildPreviewStates();
                if (states.Count == 4)
                {
                    _previewShowFirst = !_previewShowFirst;
                    PlayOneShot(_previewShowFirst ? states[0] : states[3]);
                }
            }
        }

        if (_active.Count > 0 || _shot.HasValue || _previewRows)
        {
            QueueRedraw();
        }
    }

    /// <summary>整体重建已激活分组的常驻层。</summary>
    public void SetActive(IReadOnlyList<PerformActivationGroup> states)
    {
        _previewRows = false;
        _active.Clear();
        foreach (var state in states)
        {
            _active[state.Group] = state;
        }

        QueueRedraw();
    }

    public void PlayOneShot(PerformActivationGroup state)
    {
        _shot = state;
        _shotElapsed = 0f;
        QueueRedraw();
    }

    public void Clear()
    {
        _active.Clear();
        _shot = null;
        _shotElapsed = 0f;
        QueueRedraw();
    }

    public void Replay()
    {
        VfxPreviewSupport.CenterForPreview(this);
        var states = BuildPreviewStates();
        if (states.Count == 0) return;

        _previewRows = _active.Count == 0;
        SetActive([states[0], states[3]]);
        PlayOneShot(states[3]);
        _previewCycleTimer = 0f;
    }

    private float _previewCycleTimer = -1f;
    private bool _previewShowFirst = true;

    public override void _Draw()
    {
        var breath = 0.5f + 0.5f * Mathf.Sin(_time * Mathf.Tau / BreathPeriod);

        foreach (var state in _active.Values)
        {
            var color = PerformChordColors.ColorOf(state.Group);
            var pulse = Mathf.Lerp(0.9f, 1f, breath);
            DrawRowsLit(state.Rows, state.Mirrored, pulse, 1f, color);
            DrawThread(state.BadgeCenter, state.TargetCenter, ThreadAlpha * pulse, 1f, color);
        }

        if (_previewRows)
        {
            DrawPreviewRows();
        }

        if (!_shot.HasValue)
        {
            return;
        }

        var shot = _shot.Value;
        var shotColor = PerformChordColors.ColorOf(shot.Group);

        // 一次性：亮斑沿提线从命中框中心拨到分组，到达后行才逐行点亮。
        var flick = Mathf.Clamp(_shotElapsed / FlickDuration, 0f, 1f);
        var arrived = _shotElapsed >= FlickDuration;
        var rowsLit = arrived
            ? Mathf.Clamp((_shotElapsed - FlickDuration) / RowsLitDuration, 0f, 1f)
            : 0f;

        DrawThread(shot.BadgeCenter, shot.TargetCenter, 1f, flick, shotColor, ring: arrived);
        if (!arrived)
        {
            DrawFlick(shot.TargetCenter, shot.BadgeCenter, flick);
            return;
        }

        DrawRowsLit(shot.Rows, shot.Mirrored, 1f, rowsLit, shotColor, highlight: true);
        DrawSweep(shot.Rows, _shotElapsed);
        DrawRing(shot.BadgeCenter);
        DrawFlare(shot.BadgeCenter);
    }

    /// <summary>按斜切四边形绘制行：填充用和弦色、描边统一冷白，亮了几组一眼可读。</summary>
    private void DrawRowsLit(PerformRow[] rows, bool mirrored, float alpha, float progress, Color color,
        bool highlight = false)
    {
        if (rows.Length == 0 || alpha <= 0.001f)
        {
            return;
        }

        var count = Mathf.CeilToInt(progress * rows.Length);
        for (var i = 0; i < rows.Length && i < count; i++)
        {
            var row = rows[i];
            // 填充让「已激活」读得出来：只靠 2.2px 描边时四组里亮了几组要凑近看。
            PerformRowShape.Fill(this, row.Rect, mirrored, row.Tilt,
                new Color(color, RowsFillAlpha * alpha * (highlight ? 1.5f : 1f)), _quadBuffer);

            PerformRowShape.Outline(this, row.Rect, mirrored, row.Tilt,
                new Color(NeutralRimColor, RowsOutlineAlpha * alpha), RowsOutlineWidth, _outlineBuffer);
        }
    }

    /// <summary>提线：ring 为真时到达后横向余振，读成被拨过去的弦。</summary>
    private void DrawThread(Vector2 from, Vector2 to, float alpha, float progress, Color color, bool ring = false)
    {
        if (alpha <= 0.001f || progress <= 0.001f)
        {
            return;
        }

        var end = from.Lerp(to, progress);
        var mid = from.Lerp(to, 0.5f);
        mid += new Vector2(0f, 2f);
        if (ring)
        {
            var ringT = Mathf.Clamp((_shotElapsed - FlickDuration) / FlickRingDuration, 0f, 1f);
            var sway = Mathf.Sin(ringT * Mathf.Tau * 3f) * FlickRingAmplitude * (1f - ringT);
            mid += new Vector2(sway, 0f);
        }

        _threadBuffer[0] = from;
        _threadBuffer[1] = mid;
        _threadBuffer[2] = end;
        foreach (var (width, scale) in GlowPasses)
        {
            DrawPolyline(_threadBuffer, new Color(NeutralRimColor, Mathf.Min(1f, alpha * scale)),
                width * ThreadWidth / 2f, true);
        }
    }

    /// <summary>拨过去的亮斑：从命中框中心沿提线跑到分组。</summary>
    private void DrawFlick(Vector2 from, Vector2 to, float progress)
    {
        var pos = from.Lerp(to, EaseInQuad(progress));
        var alpha = Mathf.Sin(Mathf.Clamp(progress, 0f, 1f) * Mathf.Pi) * 0.6f + 0.4f;
        DrawCircle(pos, FlickSize * 0.5f, new Color(NeutralRimColor, alpha * 0.9f));
        DrawCircle(pos, FlickSize * 1.4f, new Color(NeutralRimColor, alpha * 0.22f));
    }

    private void DrawSweep(PerformRow[] rows, float elapsed)
    {
        const float start = LifeTime * 0.10f;
        const float end = LifeTime * 0.55f;
        if (elapsed < start || elapsed > end || rows.Length == 0)
        {
            return;
        }

        var t = (elapsed - start) / (end - start);
        var top = float.MaxValue;
        var bottom = float.MinValue;
        foreach (var row in rows)
        {
            top = Mathf.Min(top, row.Rect.Position.Y);
            bottom = Mathf.Max(bottom, row.Rect.End.Y);
        }

        var y = Mathf.Lerp(top - 6f, bottom + 6f, t);
        var alpha = Mathf.Sin(t * Mathf.Pi) * 0.9f;
        var color = _shot?.Group is { } group ? PerformChordColors.ColorOf(group) : new Color("#ded8f6");
        var left = float.MaxValue;
        var right = float.MinValue;
        foreach (var row in rows)
        {
            left = Mathf.Min(left, row.Rect.Position.X);
            right = Mathf.Max(right, row.Rect.End.X);
        }

        for (var i = 0; i < 3; i++)
        {
            var width = 10f - i * 3f;
            DrawLine(new Vector2(left - 6f, y), new Vector2(right + 6f, y),
                new Color(color, alpha * (1f - i * 0.3f)), width);
        }
    }

    private void DrawRing(Vector2 center)
    {
        if (_ringTexture == null) return;

        var t = Mathf.Clamp(_shotElapsed / RingDuration, 0f, 1f);
        if (t >= 1f) return;

        var size = Mathf.Lerp(RingStartSize, RingEndSize, 1f - Mathf.Pow(1f - t, 3f));
        var color = _shot?.Group is { } group ? PerformChordColors.ColorOf(group) : new Color("#ded8f6");
        DrawTextureRect(_ringTexture,
            new Rect2(center - new Vector2(size, size) / 2f, new Vector2(size, size)), false,
            new Color(color, 0.9f * (1f - t)));
    }

    /// <summary>脉冲到达的那一下：四芒星闪光，替代原先的星 + 光点两层。</summary>
    private void DrawFlare(Vector2 center)
    {
        if (_flareTexture == null) return;

        var start = FlickDuration;
        var t = Mathf.Clamp((_shotElapsed - start) / FlareDuration, 0f, 1f);
        if (_shotElapsed < start || t >= 1f) return;

        var size = Mathf.Lerp(FlareStartSize, FlareEndSize, EaseOutCubic(t));
        var color = _shot?.Group is { } group ? PerformChordColors.ColorOf(group) : NeutralRimColor;
        DrawTextureRect(_flareTexture,
            new Rect2(center - new Vector2(size, size) / 2f, new Vector2(size, size)), false,
            new Color(color, 0.95f * (1f - t * t)));
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseInQuad(float x) => x * x;

    private List<PerformActivationGroup> BuildPreviewStates()
    {
        const float itemWidth = 112f;
        const float itemHeight = 35f;
        const float rowStep = 49f;
        const float columnGap = 10f;
        const float halfHitWidth = 160f;
        const float halfHitHeight = 150f;
        var left = -halfHitWidth - columnGap - itemWidth;
        var right = halfHitWidth + columnGap;
        var topY = -halfHitHeight + 32f - itemHeight / 2f;
        var bottomY = halfHitHeight - 32f - itemHeight / 2f;

        var states = new List<PerformActivationGroup>();
        foreach (var (group, slotBase, x, startY, step, mirrored) in
                 new (PerformChord, int, float, float, float, bool)[]
                 {
                     (PerformChord.C, 1, left, topY, rowStep, false),
                     (PerformChord.D, 4, left, bottomY, -rowStep, false),
                     (PerformChord.F, 7, right, topY, rowStep, true),
                     (PerformChord.G, 10, right, bottomY, -rowStep, true)
                 })
        {
            var rows = new PerformRow[3];
            for (var i = 0; i < 3; i++)
            {
                var slotIndex = slotBase + i;
                var offset = PerformHangStyle.Offset(slotIndex, mirrored);
                rows[i] = new PerformRow(
                    new Rect2(x + offset.X, startY + step * i + offset.Y, itemWidth, itemHeight),
                    PerformHangStyle.TiltRadians(slotIndex));
            }

            var badge = mirrored
                ? new Vector2(x + itemWidth + 14f, rows[0].Rect.Position.Y + 8f)
                : new Vector2(x - 14f, rows[0].Rect.Position.Y + 8f);
            states.Add(new PerformActivationGroup(group, rows, badge, Vector2.Zero, mirrored));
        }

        return states;
    }

    private void DrawPreviewRows()
    {
        foreach (var state in _active.Values)
        {
            var color = PerformChordColors.ColorOf(state.Group);
            foreach (var row in state.Rows)
            {
                PerformRowShape.Fill(this, row.Rect, state.Mirrored, row.Tilt,
                    new Color(color, 0.18f), _quadBuffer);
            }
        }
    }
}
