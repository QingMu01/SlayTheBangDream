using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>
/// 触键无影施法幕：五枚无框琴键切片在演奏者身前同时显现，中央长键与相邻短键下陷到伤害帧。
/// 纯表现，不参与结算；三幕分工、时间线与减法边界见 docs/mechanic-authoring.md 12.5。
/// </summary>
[Tool]
public partial class TouchKeyShadowlessCastVfx : Node2D
{
    private const string ScenePath =
        "res://BangDreamInSpire/scenes/vfx/touch_key_shadowless_cast_vfx.tscn";

    /// <summary>命中后再留一段松键淡出：本幕必须跨过伤害帧，否则压键会早于那一下。</summary>
    private const float TailAfterHit = 0.14f;

    private const float AppearSeconds = 0.05f;

    /// <summary>45ms 下陷：短促到只算一次触键。</summary>
    private const float PressSeconds = 0.045f;

    private const float ReleaseSeconds = 0.075f;

    private const float PressDepth = 8f;

    private const float PressCompression = 0.86f;

    /// <summary>被压的键：中央长键与其右侧短键（场景里 Key2 / Key3）。</summary>
    private const int PressedLongKey = 2;

    private const int PressedShortKey = 3;

    private const int KeyCount = 5;

    /// <summary>身前偏下的摆放：不盖脸，也不压住胸口核心动作。</summary>
    private static readonly Vector2 BodyOffset = new(78f, 54f);

    private const float PreviewHitMoment = 0.15f;

    private readonly List<KeyTrack> _keys = [];

    private Node2D _touch = null!;
    private ColorRect _touchEdge = null!;
    private Sprite2D _touchGlint = null!;

    private Vector2 _glintBaseScale = Vector2.One;
    private Color _glintBaseColor = Colors.White;

    /// <summary>入树后应用的世界坐标。</summary>
    private Vector2 _spawnWorld;

    /// <summary>命中时刻＝攻击动画等待；压键峰值必须落在真实伤害帧上。</summary>
    private float _hitMoment = PreviewHitMoment;

    private Tween? _tween;

    private sealed record KeyTrack(Node2D Node, ColorRect Slice, Vector2 BasePosition, Vector2 BaseScale);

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

    /// <summary>创建施法幕；hitMoment 传攻击动画的等待时长，让压键峰值与伤害同帧。</summary>
    public static TouchKeyShadowlessCastVfx? Create(Creature caster, Creature? target, float hitMoment)
    {
        if (TestMode.IsOn)
            return null;

        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(caster) is not { } casterNode)
            return null;

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<TouchKeyShadowlessCastVfx>();
        var position = target == null ? null : room.GetCreatureNode(target)?.VfxSpawnPosition;
        vfx.ConfigureCast(casterNode.VfxSpawnPosition, position, hitMoment);
        return vfx;
    }

    internal void ConfigureCast(Vector2 caster, Vector2? target, float hitMoment)
    {
        var facing = target?.X < caster.X ? -1f : 1f;
        _spawnWorld = caster + new Vector2(BodyOffset.X * facing, BodyOffset.Y);
        _hitMoment = Mathf.Clamp(hitMoment, 0.06f, 0.30f);
    }

    public override void _Ready()
    {
        _touch = GetNode<Node2D>("Touch");
        _touchEdge = GetNode<ColorRect>("Touch/Edge");
        _touchGlint = GetNode<Sprite2D>("Touch/Glint");

        _glintBaseScale = _touchGlint.Scale;
        _glintBaseColor = _touchGlint.Modulate;

        for (var i = 0; i < KeyCount; i++)
        {
            if (GetNodeOrNull<Node2D>($"Keys/Key{i}") is not { } key ||
                GetNodeOrNull<ColorRect>($"Keys/Key{i}/Slice") is not { } slice)
                continue;

            _keys.Add(new KeyTrack(key, slice, key.Position, key.Scale));
        }

        if (_spawnWorld != Vector2.Zero)
            GlobalPosition = _spawnWorld;

        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();

        if (VfxPreviewSupport.IsPreviewRun(this))
            SetUpPreview();

        ResetVisuals();

        var life = _hitMoment + TailAfterHit;
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, 1f, life);
        _tween.Finished += OnPlaybackFinished;
    }

    /// <summary>预览摆位：演奏者在左，键影在右侧身前。</summary>
    private void SetUpPreview()
    {
        VfxPreviewSupport.CenterForPreview(this);
        _hitMoment = PreviewHitMoment;
    }

    private void ResetVisuals()
    {
        foreach (var key in _keys)
        {
            key.Node.Position = key.BasePosition;
            key.Node.Scale = key.BaseScale;
            SetAlpha(key.Slice, 0f);
        }

        _touch.Position = Vector2.Zero;
        _touchEdge.SetInstanceShaderParameter("strength", 0f);
        _touchGlint.Modulate = new Color(_glintBaseColor.R, _glintBaseColor.G, _glintBaseColor.B, 0f);
    }

    private void ApplyState(float progress)
    {
        var time = Mathf.Clamp(progress, 0f, 1f) * (_hitMoment + TailAfterHit);

        var appear = Mathf.Clamp(time / AppearSeconds, 0f, 1f);
        // 松键从命中帧开始，淡出与它同时启动：命中后 0.1s 内本幕必须让出画面。
        var release = Mathf.Clamp((time - _hitMoment) / ReleaseSeconds, 0f, 1f);
        var fade = 1f - Mathf.Clamp((time - _hitMoment - 0.02f) / (TailAfterHit - 0.02f), 0f, 1f);
        var press = Mathf.Clamp((time - (_hitMoment - PressSeconds - 0.01f)) / PressSeconds, 0f, 1f);
        press = EaseOutCubic(press) * (1f - EaseInQuad(release));

        for (var i = 0; i < _keys.Count; i++)
        {
            var key = _keys[i];
            var pressed = i == PressedLongKey || i == PressedShortKey;

            // 未按下的键只跟着共振一下：整组一起压会读成喷溅，不是触键。
            var resonance = pressed ? 0f : 0.018f * press * Mathf.Abs(Mathf.Sin(time * 46f));
            var compress = pressed ? Mathf.Lerp(1f, PressCompression, press) : 1f - resonance;

            key.Node.Position = key.BasePosition + new Vector2(0f, press * (pressed ? PressDepth : PressDepth * 0.25f));
            key.Node.Scale = new Vector2(key.BaseScale.X * Mathf.Lerp(1f, 1.03f, press), key.BaseScale.Y * compress);

            var envelope = appear * fade;
            // 被压的两枚键更实：这一下按的是哪两个键要一眼看得出来。
            SetAlpha(key.Slice, envelope * (pressed ? Mathf.Lerp(0.86f, 1f, press) : 0.72f));
        }

        // 触点必须跟被压的键一起下陷，否则会浮在键面上。
        _touch.Position = new Vector2(0f, press * PressDepth);
        var contact = Mathf.Clamp((time - (_hitMoment - 0.06f)) / 0.06f, 0f, 1f);
        var contactFade = 1f - Mathf.Clamp((time - _hitMoment) / 0.07f, 0f, 1f);
        var strength = EaseInQuad(contact) * contactFade;
        _touchEdge.SetInstanceShaderParameter("strength", strength);
        _touchGlint.Modulate = new Color(_glintBaseColor.R, _glintBaseColor.G, _glintBaseColor.B,
            _glintBaseColor.A * strength);
        _touchGlint.Scale = _glintBaseScale * Mathf.Lerp(0.7f, 1.25f, strength);
    }

    /// <summary>本组 shader 覆写 COLOR，modulate 不生效，透明度必须写 instance uniform。</summary>
    private static void SetAlpha(Control item, float alpha)
    {
        item.SetInstanceShaderParameter("alpha", Mathf.Clamp(alpha, 0f, 1f));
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

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseInQuad(float x) => x * x;
}
