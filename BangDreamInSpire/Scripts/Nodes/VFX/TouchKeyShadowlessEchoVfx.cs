using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>
/// 触键无影余音幕：命中点凝出一颗蓝色玻璃回波球，沿浅弧飞回演奏者的余音锚点并收束。
/// 纯表现、不结算；只表示本次有收益，数值由既有 UI 表达（docs/mechanic-authoring.md 12.5）。
/// </summary>
[Tool]
public partial class TouchKeyShadowlessEchoVfx : Node2D
{
    private const string ScenePath =
        "res://BangDreamInSpire/scenes/vfx/touch_key_shadowless_echo_vfx.tscn";

    private const float FlySeconds = 0.26f;

    private const float AbsorbStart = 0.245f;

    private const float AbsorbEnd = 0.375f;

    private const float Life = AbsorbEnd + 0.005f;

    /// <summary>回程弧高（px）：浅弧，别绕到敌人头顶意图上去。</summary>
    private const float ArcBow = 52f;

    private const float OrbBaseSize = 96f;

    /// <summary>复用的回波 shader 覆写 COLOR，淡入淡出只能走各自的强度 uniform。</summary>
    private const float TrailStrength = 0.72f;

    /// <summary>落点抬到环绕件中心附近，环才不会砸在角色的脚上。</summary>
    internal static readonly Vector2 CasterAnchorLift = new(0f, -22f);

    private static readonly Vector2 PreviewCasterLocal = new(-560f, -70f);

    private Node2D _flight = null!;
    private ColorRect _orb = null!;
    private ColorRect _trail = null!;
    private Node2D _absorb = null!;
    private Sprite2D _ring = null!;

    private Vector2 _ringBaseScale = Vector2.One;
    private Color _ringBaseColor = Colors.White;

    /// <summary>入树后应用的世界坐标（命中点）。</summary>
    private Vector2 _spawnWorld;

    /// <summary>演奏者余音锚点在本节点局部坐标系里的位置（回弦终点）。</summary>
    private Vector2 _casterLocal = PreviewCasterLocal;

    private Vector2 _control;

    private Tween? _tween;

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

    /// <summary>
    /// 播放余音回弦。起点必须在伤害前缓存：目标被打死后再查活体节点会拿不到位置。
    /// </summary>
    public static void Spawn(Vector2 hitWorld, Creature? caster)
    {
        if (TestMode.IsOn)
            return;

        var room = NCombatRoom.Instance;
        if (room == null)
            return;

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<TouchKeyShadowlessEchoVfx>();
        vfx._spawnWorld = hitWorld;
        vfx._casterLocal = room.GetCreatureNode(caster) is { } casterNode
            ? casterNode.VfxSpawnPosition - hitWorld + CasterAnchorLift
            : PreviewCasterLocal;

        // 挂独立战斗 VFX 容器：目标死亡 / 节点移除时本幕要能继续飞完。
        room.CombatVfxContainer.AddChildSafely(vfx);
    }

    /// <summary>合成预览接口：手工指定回弦终点（相对本节点）。</summary>
    public void ConfigureStage(Vector2 casterLocal)
    {
        _casterLocal = casterLocal;
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _flight = GetNode<Node2D>("Flight");
        _orb = GetNode<ColorRect>("Flight/Orb");
        _trail = GetNode<ColorRect>("Flight/Trail");
        _absorb = GetNode<Node2D>("Absorb");
        _ring = GetNode<Sprite2D>("Absorb/Ring");

        _ringBaseScale = _ring.Scale;
        _ringBaseColor = _ring.Modulate;

        if (_spawnWorld != Vector2.Zero)
            GlobalPosition = _spawnWorld;

        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();

        if (VfxPreviewSupport.IsPreviewRun(this) && _spawnWorld == Vector2.Zero)
        {
            VfxPreviewSupport.CenterForPreview(this);
            _casterLocal = PreviewCasterLocal;
        }

        ApplyGeometry();
        ResetVisuals();

        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, 1f, Life);
        _tween.Finished += OnPlaybackFinished;
    }

    /// <summary>航路与拖尾摆位：浅弧、拖尾埋半个球径进球体，别在球心留硬分界。</summary>
    private void ApplyGeometry()
    {
        var travel = _casterLocal;
        var normal = travel.LengthSquared() > 0.01f ? new Vector2(-travel.Y, travel.X).Normalized() : Vector2.Up;
        // 优先向上去：底部是 UI，顶部只是意图条，浅弧从中间绕过去。
        if (normal.Y > 0f)
            normal = -normal;

        _control = travel * 0.5f + normal * ArcBow;
        _absorb.Position = _casterLocal;

        _trail.PivotOffset = _trail.Size * 0.5f;
        _trail.Position = new Vector2(-_trail.Size.X * 0.5f - OrbBaseSize * 0.16f, 0f) - _trail.Size * 0.5f;
    }

    private void ResetVisuals()
    {
        _flight.Position = Vector2.Zero;
        _flight.Rotation = 0f;
        _flight.Scale = Vector2.One;
        _orb.SetInstanceShaderParameter("intensity", 0f);
        _trail.SetInstanceShaderParameter("strength", 0f);
        _absorb.Visible = false;
        _ring.Scale = _ringBaseScale;
        _ring.Modulate = _ringBaseColor;
    }

    private void ApplyState(float progress)
    {
        var time = Mathf.Clamp(progress, 0f, 1f) * Life;
        ApplyFlight(time);
        ApplyAbsorb(time);
    }

    /// <summary>单球浅弧：出发时弹一下，临近锚点收小，交给收束环。</summary>
    private void ApplyFlight(float time)
    {
        var local = Mathf.Clamp(time / FlySeconds, 0f, 1f);
        var visible = time < FlySeconds + 0.01f;
        _flight.Visible = visible;
        if (!visible)
            return;

        // 先慢后快：像被余音体系吸回去，而不是自己飞走。
        var travel = Mathf.Lerp(local, EaseInQuad(local), 0.55f);
        var position = QuadraticBezier(Vector2.Zero, _control, _casterLocal, travel);
        var ahead = QuadraticBezier(Vector2.Zero, _control, _casterLocal, Mathf.Min(travel + 0.04f, 1f)) - position;

        _flight.Position = position;
        _flight.Rotation = ahead.LengthSquared() > 0.001f ? ahead.Angle() : Mathf.Pi;

        var pop = Mathf.Lerp(0.55f, 1f, Mathf.Clamp(local / 0.20f, 0f, 1f));
        var shrink = Mathf.Lerp(1f, 0.66f, Mathf.Clamp((local - 0.74f) / 0.26f, 0f, 1f));
        var size = pop * shrink;
        // 整颗球按航向略微拉长给速度感，拖尾作为子节点一起缩。
        _flight.Scale = new Vector2(size * 1.08f, size * 0.94f);

        var fadeIn = Mathf.Clamp(local / 0.16f, 0f, 1f);
        var fadeOut = 1f - Mathf.Clamp((local - 0.86f) / 0.14f, 0f, 1f);
        var alpha = fadeIn * fadeOut;
        _orb.SetInstanceShaderParameter("intensity", alpha);
        _trail.SetInstanceShaderParameter("strength", TrailStrength * alpha);
        _orb.SetInstanceShaderParameter("phase", local);
    }

    /// <summary>抵达收束：约 40px 的小环从外收成一点，接上余音环绕件的聚集。</summary>
    private void ApplyAbsorb(float time)
    {
        var local = Mathf.Clamp((time - AbsorbStart) / (AbsorbEnd - AbsorbStart), 0f, 1f);
        var visible = time >= AbsorbStart;
        _absorb.Visible = visible;
        if (!visible)
            return;

        var envelope = Mathf.Sin(Mathf.Pi * Mathf.Clamp(local * 1.35f, 0f, 1f));
        _ring.Scale = _ringBaseScale * Mathf.Lerp(1.45f, 0.25f, EaseOutCubic(local));
        _ring.Modulate = new Color(_ringBaseColor.R, _ringBaseColor.G, _ringBaseColor.B,
            _ringBaseColor.A * envelope);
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

    private static Vector2 QuadraticBezier(Vector2 p0, Vector2 control, Vector2 p1, float u)
    {
        var inverse = 1f - u;
        return inverse * inverse * p0 + 2f * inverse * u * control + u * u * p1;
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseInQuad(float x) => x * x;
}
