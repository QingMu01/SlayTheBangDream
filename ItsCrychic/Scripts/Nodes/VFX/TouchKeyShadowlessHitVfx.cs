using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>
/// 触键无影命中幕：火花在接触点爆开，声波扩散后留下迟到的回声。
/// 纯表现，设计与层结构见 docs/touch-key-shadowless-vfx-design.md。
/// </summary>
[Tool]
public partial class TouchKeyShadowlessHitVfx : Node2D
{
    private const string ScenePath =
        "res://ItsCrychic/scenes/vfx/touch_key_shadowless_hit_vfx.tscn";

    private const string ShadowTexturePath =
        "res://ItsCrychic/images/vfx/touch_key_shadowless/fx_eriko1_skill0_tex_051.png";
    private const string ImpactTexturePath =
        "res://ItsCrychic/images/vfx/touch_key_shadowless/fx_croceair1_tex_106.png";

    private const float Life = 0.38f;
    private const float DesignWidth = 260f;
    private const float DesignHeight = 180f;
    private const float TargetWidthRatio = 0.74f;
    private const float MaxVisibleWidth = 220f;
    private const int WavePointCount = 24;

    private static readonly Color SparkOutline = new("#142253");
    private static readonly Color SparkWarm = new("#ffad80");
    private static readonly Color SparkCore = new("#ffe9d3");
    private static readonly Color ResonanceTint = new("#a8d7ff");
    private static readonly Color ResonanceCore = new("#f4fbff");
    private static readonly Color ShadowTint = new("#7f8eb8");

    private Vector2 _spawnWorld;
    private float _incomingAngle;
    private float _bodyFit = 1f;
    private float _time;
    private bool _configured;
    private Tween? _tween;

    private Sprite2D? _shadow;
    private Sprite2D? _impact;

    private readonly Vector2[] _tailPath = new Vector2[WavePointCount];
    private readonly Color[] _tailColors = new Color[WavePointCount];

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

    [Export(PropertyHint.Range, "0.5,1.4,0.05")]
    public float PreviewBodyFit
    {
        get => _bodyFit;
        set
        {
            _bodyFit = Mathf.Clamp(value, 0.50f, 1.40f);
            if (VfxPreviewSupport.IsPreviewRun(this))
                Replay();
        }
    }

    /// <summary>命中位置由目标决定，攻击方向控制整幕的朝向。</summary>
    public static TouchKeyShadowlessHitVfx? Create(Creature target, Creature? caster)
    {
        if (TestMode.IsOn)
            return null;

        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(target) is not { } targetNode)
            return null;

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<TouchKeyShadowlessHitVfx>();
        vfx._spawnWorld = targetNode.VfxSpawnPosition;
        vfx.FitTarget(targetNode.Hitbox.Size);
        if (caster != null && room.GetCreatureNode(caster) is { } casterNode)
        {
            var direction = vfx._spawnWorld - casterNode.VfxSpawnPosition;
            vfx._incomingAngle = direction.LengthSquared() > 0.01f ? direction.Angle() : 0f;
        }

        return vfx;
    }

    internal void FitTarget(Vector2 hitbox)
    {
        if (hitbox is not { X: > 0f, Y: > 0f })
            return;

        var widthFit = hitbox.X * TargetWidthRatio / DesignWidth;
        var heightFit = hitbox.Y * 0.72f / DesignHeight;
        var maxFit = MaxVisibleWidth / DesignWidth;
        _bodyFit = Mathf.Clamp(Mathf.Min(Mathf.Min(widthFit, heightFit), maxFit), 0.68f, 1.10f);
        _configured = true;
        if (IsNodeReady() && VfxPreviewSupport.IsPreviewRun(this))
            Replay();
    }

    /// <summary>合成舞台使用固定体型和来袭方向，便于核对命中层与迟影层。</summary>
    public void ConfigureStage(float bodyFit, float incomingAngle)
    {
        _bodyFit = Mathf.Clamp(bodyFit, 0.68f, 1.10f);
        _incomingAngle = incomingAngle;
        _configured = true;
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        BuildSprites();

        if (_spawnWorld != Vector2.Zero)
            GlobalPosition = _spawnWorld;

        Rotation = _incomingAngle;
        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();

        if (VfxPreviewSupport.IsPreviewRun(this) && !_configured)
        {
            VfxPreviewSupport.CenterForPreview(this);
            _bodyFit = 1f;
            _incomingAngle = 0f;
        }

        Rotation = _incomingAngle;
        _time = 0f;
        ApplyState(0f);

        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, 1f, Life);
        _tween.Finished += OnPlaybackFinished;
    }

    private void BuildSprites()
    {
        if (_shadow != null)
            return;

        _shadow = CreateSprite("Shadow", LoadTexture(ShadowTexturePath), CanvasItemMaterial.BlendModeEnum.Mix);
        _impact = CreateSprite("Impact", LoadTexture(ImpactTexturePath), CanvasItemMaterial.BlendModeEnum.Add);
    }

    private Texture2D? LoadTexture(string path)
    {
        if (VfxPreviewSupport.IsPreviewRun(this) || VfxPreviewSupport.IsStudioPreview(this))
            return GD.Load<Texture2D>(path);

        var cached = BangDreamPreloadManager.GetTexture2D(path);
        return cached ?? GD.Load<Texture2D>(path);
    }

    private Sprite2D? CreateSprite(string name, Texture2D? texture,
        CanvasItemMaterial.BlendModeEnum blendMode)
    {
        if (texture == null)
            return null;

        var sprite = new Sprite2D
        {
            Name = name,
            Texture = texture,
            Centered = true,
            Visible = false,
            Material = new CanvasItemMaterial { BlendMode = blendMode }
        };
        AddChild(sprite);
        return sprite;
    }

    private void ApplyState(float progress)
    {
        _time = Mathf.Clamp(progress, 0f, 1f) * Life;
        ApplyTextureState(_time);
        QueueRedraw();
    }

    private void ApplyTextureState(float time)
    {
        ApplyShadow(time);
        ApplyImpact(time);
    }

    private void ApplyShadow(float time)
    {
        if (_shadow == null)
            return;

        var appear = EaseOutCubic(Mathf.Clamp((time - 0.105f) / 0.045f, 0f, 1f));
        var fade = 1f - Mathf.Clamp((time - 0.275f) / 0.075f, 0f, 1f);
        var alpha = appear * fade * 0.30f;
        _shadow.Visible = alpha > 0.001f;
        _shadow.Position = new Vector2(Mathf.Lerp(-50f, 5f, appear), 8f) * _bodyFit;
        _shadow.Scale = new Vector2(0.48f, 0.34f) * _bodyFit * Mathf.Lerp(0.78f, 1.05f, appear);
        _shadow.Rotation = -0.05f;
        _shadow.SelfModulate = WithAlpha(ShadowTint, alpha);
    }

    private void ApplyImpact(float time)
    {
        if (_impact == null)
            return;

        var appear = Mathf.Clamp((time - 0.025f) / 0.018f, 0f, 1f);
        var fade = 1f - Mathf.Clamp((time - 0.105f) / 0.075f, 0f, 1f);
        var alpha = appear * fade * 0.90f;
        _impact.Visible = alpha > 0.001f;
        _impact.Position = new Vector2(8f, 0f) * _bodyFit;
        _impact.Scale = Vector2.One * _bodyFit * Mathf.Lerp(0.14f, 0.25f, appear);
        _impact.Rotation = 1.16f;
        _impact.SelfModulate = WithAlpha(ResonanceCore, alpha);
    }

    public override void _Draw()
    {
        DrawSparkBurst(_time);
        DrawContact(_time);
        DrawDelayedStroke(_time);
        DrawResidualWave(_time);
    }

    private void DrawSparkBurst(float time)
    {
        var appear = Mathf.Clamp((time - 0.018f) / 0.040f, 0f, 1f);
        var fade = 1f - Mathf.Clamp((time - 0.105f) / 0.105f, 0f, 1f);
        var alpha = EaseOutCubic(appear) * fade;
        if (alpha <= 0.001f)
            return;

        var fit = _bodyFit;
        var center = new Vector2(8f, 0f) * fit;
        var progress = EaseOutCubic(appear);
        var radius = Mathf.Lerp(5f, 46f, progress) * fit;

        for (var index = 0; index < 8; index++)
        {
            var angle = -Mathf.Pi * 0.85f + index * Mathf.Tau / 8f;
            var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var length = radius * (0.74f + (index % 3) * 0.12f);
            var inner = center + direction * (2f * fit);
            var outer = center + direction * length;
            var sparkColor = index % 3 == 0 ? ResonanceCore : SparkWarm;

            DrawLine(inner, outer, WithAlpha(SparkOutline, alpha * 0.70f),
                Mathf.Max(3f, 4.8f * fit), true);
            DrawLine(inner, outer, WithAlpha(sparkColor, alpha * 0.86f),
                Mathf.Max(1.2f, 2.0f * fit), true);
        }

        DrawCircle(center, Mathf.Lerp(4.5f, 1.5f, progress) * fit,
            WithAlpha(SparkCore, alpha * 0.90f));
    }

    private void DrawContact(float time)
    {
        var progress = Mathf.Clamp((time - 0.055f) / 0.19f, 0f, 1f);
        if (progress <= 0f || progress >= 1f)
            return;

        var fit = _bodyFit;
        var pulse = Mathf.Sin(Mathf.Pi * progress);
        var center = new Vector2(8f, 0f) * fit;
        var radius = Mathf.Lerp(10f, 74f, EaseOutCubic(progress)) * fit;
        var alpha = pulse * 0.70f;

        DrawArc(center, radius, -1.18f, 1.18f, 20, WithAlpha(ResonanceTint, alpha),
            Mathf.Max(1.2f, 2.2f * fit), true);
        DrawArc(center, radius * 0.92f, Mathf.Pi - 1.18f, Mathf.Pi + 1.18f, 20,
            WithAlpha(ResonanceTint, alpha * 0.72f), Mathf.Max(1f, 1.5f * fit), true);

        var flash = Mathf.Clamp((time - 0.055f) / 0.035f, 0f, 1f) *
            (1f - Mathf.Clamp((time - 0.115f) / 0.055f, 0f, 1f));
        if (flash <= 0f)
            return;

        DrawLine(new Vector2(8f, -25f) * fit, new Vector2(8f, 25f) * fit,
            WithAlpha(ResonanceCore, flash * 0.90f), Mathf.Max(1.4f, 2.6f * fit), true);
        DrawLine(new Vector2(8f, -34f) * fit, new Vector2(8f, 34f) * fit,
            WithAlpha(ResonanceTint, flash * 0.30f), Mathf.Max(3f, 5f * fit), true);
    }

    private void DrawDelayedStroke(float time)
    {
        var progress = Mathf.Clamp((time - 0.105f) / 0.16f, 0f, 1f);
        if (progress <= 0f || progress >= 1f)
            return;

        var fit = _bodyFit;
        var envelope = Mathf.Sin(Mathf.Pi * progress);
        var travel = EaseInOut(progress);
        var start = new Vector2(Mathf.Lerp(-62f, -32f, travel), Mathf.Lerp(10f, 6f, travel)) * fit;
        var middle = new Vector2(Mathf.Lerp(-34f, -12f, travel), Mathf.Lerp(7f, 3f, travel)) * fit;
        var tip = new Vector2(Mathf.Lerp(-5f, 2f, travel), 1f) * fit;
        var alpha = envelope * 0.34f;

        DrawTaperedStroke(start, middle, tip, SparkOutline, ShadowTint, alpha * 0.90f,
            Mathf.Max(2.4f, 4.5f * fit), Mathf.Max(1f, 1.7f * fit));
    }

    private void DrawResidualWave(float time)
    {
        var progress = Mathf.Clamp((time - 0.19f) / 0.19f, 0f, 1f);
        if (progress <= 0f || progress >= 1f)
            return;

        var fit = _bodyFit;
        var envelope = Mathf.Sin(Mathf.Pi * progress);
        var start = Mathf.Lerp(-16f, 3f, progress) * fit;
        var end = Mathf.Lerp(47f, 93f, progress) * fit;
        var amplitude = Mathf.Lerp(8f, 17f, EaseOutCubic(progress)) * fit;
        var phase = progress * Mathf.Pi * 1.6f;

        for (var index = 0; index < WavePointCount; index++)
        {
            var t = index / (float)(WavePointCount - 1);
            var x = Mathf.Lerp(start, end, t);
            var y = Mathf.Sin(t * Mathf.Tau * 1.35f + phase) * amplitude;
            _tailPath[index] = new Vector2(x, y);
            _tailColors[index] = WithAlpha(ResonanceTint,
                envelope * (0.28f + 0.54f * Mathf.Sin(Mathf.Pi * t)));
        }

        DrawPolylineColors(_tailPath, _tailColors, Mathf.Max(1f, 1.8f * fit), true);
    }

    private void DrawTaperedStroke(Vector2 start, Vector2 middle, Vector2 tip,
        Color outline, Color body, float alpha, float outlineWidth, float bodyWidth)
    {
        var points = new[] { start, middle, tip };
        DrawPolyline(points, WithAlpha(outline, alpha), outlineWidth, true);
        DrawPolyline(points, WithAlpha(body, alpha), bodyWidth, true);
    }

    private static Color WithAlpha(Color color, float alpha) => new(color, Mathf.Clamp(alpha, 0f, 1f));

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseInOut(float x)
    {
        return x < 0.5f
            ? 2f * x * x
            : 1f - Mathf.Pow(-2f * x + 2f, 2f) / 2f;
    }

    private void OnPlaybackFinished()
    {
        if (VfxPreviewSupport.ShouldSelfFree(this))
        {
            this.QueueFreeSafely();
            return;
        }

        if (LoopPreview)
            Replay();
    }
}
