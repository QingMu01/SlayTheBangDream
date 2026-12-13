using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>
/// 触键无影命中幕：五枚暖桃键片同时压进目标体表，暖白亮芯闪一次，灰影慢半拍追上后被抹键线扫掉。
/// 纯表现，不参与结算；唯一峰值与迟到影的时间线见 docs/mechanic-authoring.md 12.5。
/// </summary>
[Tool]
public partial class TouchKeyShadowlessHitVfx : Node2D
{
    private const string ScenePath =
        "res://BangDreamInSpire/scenes/vfx/touch_key_shadowless_hit_vfx.tscn";

    private const float Life = 0.36f;

    /// <summary>身体框设计基准：键组按命中框缩放，不按 Boss 体型无限放大。</summary>
    private static readonly Vector2 DesignBodySize = new(320f, 300f);

    /// <summary>五键群组可见宽度（长键 52 × 3 + 两道缝 + 底形外扩，见场景几何）。</summary>
    private const float GroupWidth = 240f;

    /// <summary>键组可见高度（含底形外扩）。</summary>
    private const float GroupHeight = 128f;

    /// <summary>键组宽占目标宽度的比例与绝对上限：不盖过头顶意图与选中框。</summary>
    private const float TargetWidthRatio = 0.78f;

    private const float MaxVisibleWidth = 280f;

    /// <summary>低于这个宽度就省掉两枚短键：三枚长键才读得出键位。</summary>
    private const float ShortKeyBodyWidth = 140f;

    /// <summary>同时压键：下陷到峰值后不再回弹，靠熄灭退场。</summary>
    private const float PressSeconds = 0.045f;

    private const float MainFadeStart = 0.045f;

    private const float MainFadeEnd = 0.125f;

    /// <summary>暖白亮芯的起亮、最高亮平台与熄灭；平台不超过两帧。</summary>
    private const float CoreRiseEnd = 0.012f;

    private const float CoreHoldEnd = 0.033f;

    private const float CoreFadeEnd = 0.075f;

    /// <summary>迟到影：出现、追齐、被抹掉。</summary>
    /// <summary>迟到影要等暖桃实体开始熄灭才出现，否则整段读成同一层。</summary>
    private const float ShadowStart = 0.095f;

    private const float ShadowAlignEnd = 0.205f;

    private const float WipeStart = 0.210f;

    private const float WipeEnd = 0.262f;

    private const float SliverStart = 0.262f;

    private const float SliverEnd = 0.330f;

    /// <summary>压键深度与纵向压缩：中央长键最狠，远端长键只轻颤。</summary>
    private const float PressDepthMain = 9f;

    private const float PressDepthSide = 6f;

    private const float PressDepthFar = 3.5f;

    private const float CompressMain = 0.82f;

    private const float CompressSide = 0.90f;

    private const float CompressFar = 0.94f;

    /// <summary>迟到影：沿攻击方向反向的位移与下移；追齐要够慢，「影子慢半拍」才看得出来。</summary>
    private const float ShadowTrailWorld = 24f;

    private const float ShadowDropWorld = 8f;

    /// <summary>抹键线扫过的横向范围（设计单位）：从一端向另一端抹过去。</summary>
    private const float WipeLeft = -124f;

    private const float WipeRight = 124f;

    private const int KeyCount = 5;

    private const int CentralLongKey = 2;

    private const int SmallShortKeys = 1;

    private const int LargeShortKeys = 3;

    private readonly List<KeyTrack> _keys = [];
    private readonly List<ShadowTrack> _shadow = [];

    private Node2D _keysRoot = null!;
    private Node2D _shadowRoot = null!;
    private ColorRect _core = null!;
    private ColorRect _wipeLine = null!;
    private ColorRect _sliver = null!;

    private Vector2 _coreCenter = new(-29f, 0f);

    private Vector2 _coreSize = new(84f, 4f);

    private Vector2 _coreWorldSize = new(104f, 5f);

    private Vector2 _wipeSize = new(244f, 5f);

    private float _bodyFit = 1f;

    private bool _hideShortKeys;

    /// <summary>入树后应用的世界坐标。</summary>
    private Vector2 _spawnWorld;

    /// <summary>来波方向：迟到影往这个方向的反面退，才读成「没跟上」。</summary>
    private float _incomingAngle;

    private bool _configured;

    private Tween? _tween;

    private sealed record KeyTrack(
        Node2D Node,
        ColorRect Slice,
        Vector2 BasePosition,
        Vector2 BaseScale,
        int Kind,
        float PressDepth,
        float Compress);

    private sealed record ShadowTrack(Node2D Node, ColorRect Slice, Vector2 BasePosition, float Left, float Right);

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

    /// <summary>预览时用第几档体型（1 = 标准）。</summary>
    [Export(PropertyHint.Range, "0.5,1.6,0.05")]
    public float PreviewBodyFit
    {
        get => _bodyFit;
        set
        {
            _bodyFit = Mathf.Clamp(value, 0.45f, 1.6f);
            if (VfxPreviewSupport.IsPreviewRun(this))
                Replay();
        }
    }

    /// <summary>
    /// 伤害前缓存命中点世界坐标：致死与溢出伤害时目标节点随后就查不到了，余音回弦只能靠这份缓存。
    /// </summary>
    public static Vector2 CaptureHitWorld(Creature target, Creature? caster)
    {
        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(target) is { } targetNode)
            return targetNode.VfxSpawnPosition;

        var fallback = room?.GetCreatureNode(caster)?.VfxSpawnPosition;
        return fallback + new Vector2(320f, 0f) ?? Vector2.Zero;
    }

    /// <summary>创建命中幕；caster 只用来定来波方向（迟到影的退向）。</summary>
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
            vfx._incomingAngle = (vfx._spawnWorld - casterNode.VfxSpawnPosition).Angle();

        return vfx;
    }

    internal void FitTarget(Vector2 hitbox)
    {
        _hideShortKeys = hitbox.X is > 0f and < ShortKeyBodyWidth;
        if (hitbox is { X: > 0f, Y: > 0f })
        {
            var widthFit = hitbox.X * TargetWidthRatio / GroupWidth;
            var heightFit = hitbox.Y * 0.52f / GroupHeight;
            var fit = Mathf.Min(Mathf.Min(widthFit, heightFit), MaxVisibleWidth / GroupWidth);
            _bodyFit = Mathf.Clamp(fit, 0.45f, 1.6f);
            _configured = true;
        }
    }

    /// <summary>合成预览接口：手工指定体型与来波方向。</summary>
    public void ConfigureStage(float bodyFit, float incomingAngle)
    {
        _bodyFit = Mathf.Clamp(bodyFit, 0.45f, 1.6f);
        _incomingAngle = incomingAngle;
        _hideShortKeys = false;
        _configured = true;
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _keysRoot = GetNode<Node2D>("Keys");
        _shadowRoot = GetNode<Node2D>("Shadow");
        _core = GetNode<ColorRect>("Core");
        _wipeLine = GetNode<ColorRect>("WipeLine");
        _sliver = GetNode<ColorRect>("Sliver");

        for (var i = 0; i < KeyCount; i++)
        {
            if (GetNodeOrNull<Node2D>($"Keys/Key{i}") is not { } key ||
                GetNodeOrNull<ColorRect>($"Keys/Key{i}/Slice") is not { } slice)
                continue;

            var (kind, depth, compress) = KindOf(i);
            _keys.Add(new KeyTrack(key, slice, key.Position, key.Scale, kind, depth, compress));
        }

        for (var i = 0; i < KeyCount; i++)
        {
            if (GetNodeOrNull<Node2D>($"Shadow/Key{i}") is not { } shadowNode ||
                GetNodeOrNull<ColorRect>($"Shadow/Key{i}/Slice") is not { } shadowSlice)
                continue;

            var half = shadowSlice.Size.X * 0.5f;
            _shadow.Add(new ShadowTrack(shadowNode, shadowSlice, shadowNode.Position,
                shadowNode.Position.X - half, shadowNode.Position.X + half));
        }

        if (_spawnWorld != Vector2.Zero)
            GlobalPosition = _spawnWorld;

        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    /// <summary>0/4 是远端长键、1/3 是短键、2 是中央长键。</summary>
    private static (int Kind, float Depth, float Compress) KindOf(int index) => index switch
    {
        SmallShortKeys or LargeShortKeys => (1, PressDepthSide, CompressSide),
        CentralLongKey => (2, PressDepthMain, CompressMain),
        _ => (0, PressDepthFar, CompressFar),
    };

    public void Replay()
    {
        _tween?.Kill();

        if (VfxPreviewSupport.IsPreviewRun(this) && !_configured)
        {
            VfxPreviewSupport.CenterForPreview(this);
            _bodyFit = 1f;
            _incomingAngle = 0f;
        }

        ApplyGeometry();
        ResetVisuals();

        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, 1f, Life);
        _tween.Finished += OnPlaybackFinished;
    }

    /// <summary>键组按体型缩放；亮芯、抹键线与声纹按世界尺寸重算，避免小体型把亮芯缩成一条缝。</summary>
    private void ApplyGeometry()
    {
        var fit = _bodyFit;
        _keysRoot.Scale = Vector2.One * fit;
        _shadowRoot.Scale = Vector2.One * fit;

        for (var i = 0; i < _keys.Count; i++)
        {
            var shortKey = _keys[i].Kind == 1;
            _keys[i].Node.Visible = !(shortKey && _hideShortKeys);
        }

        for (var i = 0; i < _shadow.Count; i++)
        {
            var shortKey = i is SmallShortKeys or LargeShortKeys;
            _shadow[i].Node.Visible = !(shortKey && _hideShortKeys);
        }

        // 亮芯竖着落在中央长键与左侧短键的缝上；宽度给下限，小体型也读得出一条芯。
        _coreWorldSize = new Vector2(_coreSize.X * fit, Mathf.Max(3.6f, _coreSize.Y * fit));
        ConfigureQuad(_core, _coreWorldSize,
            new Vector2(_coreCenter.X * fit, _coreCenter.Y * fit), Mathf.Pi * 0.5f);

        _wipeSize = new Vector2(244f * fit, Mathf.Max(3.5f, 5f * fit));
        ConfigureQuad(_wipeLine, _wipeSize, Vector2.Zero);
        ConfigureQuad(_sliver, new Vector2(130f * fit, 24f * fit), new Vector2(0f, 6f * fit));
    }

    /// <summary>摆好一块会旋转的 shader 画布：尺寸、中心、pivot 三件一起写。</summary>
    private static void ConfigureQuad(Control quad, Vector2 size, Vector2 center, float rotation = 0f)
    {
        quad.Size = size;
        quad.Position = center - size * 0.5f;
        quad.PivotOffset = size * 0.5f;
        quad.SetInstanceShaderParameter("quad_size", size);
        quad.Rotation = rotation;
    }

    private void ResetVisuals()
    {
        foreach (var key in _keys)
        {
            key.Node.Position = key.BasePosition;
            key.Node.Scale = key.BaseScale;
            SetAlpha(key.Slice, 0f);
        }

        foreach (var track in _shadow)
        {
            track.Node.Visible = false;
            track.Slice.SetInstanceShaderParameter("wipe", 0f);
            track.Slice.SetInstanceShaderParameter("alpha", 0f);
        }

        _core.SetInstanceShaderParameter("strength", 0f);
        _wipeLine.SetInstanceShaderParameter("strength", 0f);
        _wipeLine.Visible = false;
        _sliver.SetInstanceShaderParameter("alpha", 0f);
    }

    private void ApplyState(float progress)
    {
        var time = Mathf.Clamp(progress, 0f, 1f) * Life;

        var press = EaseOutCubic(Mathf.Clamp(time / PressSeconds, 0f, 1f));
        var fade = 1f - Mathf.Clamp((time - MainFadeStart) / (MainFadeEnd - MainFadeStart), 0f, 1f);

        ApplyKeys(press, fade);
        ApplyCore(time, press);
        ApplyShadow(time);
        ApplyWipe(time);
        ApplySliver(time);
    }

    /// <summary>五键同压：整组一起下陷、一起熄灭，没有第二下。</summary>
    private void ApplyKeys(float press, float fade)
    {
        for (var i = 0; i < _keys.Count; i++)
        {
            var key = _keys[i];
            var compress = Mathf.Lerp(1f, key.Compress, press);

            key.Node.Position = key.BasePosition + new Vector2(0f, press * key.PressDepth);
            key.Node.Scale = new Vector2(key.BaseScale.X * Mathf.Lerp(1f, 1.03f, press), key.BaseScale.Y * compress);

            SetAlpha(key.Slice, fade);
        }
    }

    /// <summary>
    /// 唯一峰值：一条窄暖白亮芯从键缝里挤出来，高亮维持两帧就收。
    /// 峰值不靠 HDR 过曝（战斗视口的 hdr_2d 未必生效），而是亮芯 + 键面瞬亮同时给。
    /// </summary>
    private void ApplyCore(float time, float press)
    {
        float strength;
        if (time < CoreRiseEnd)
            strength = Mathf.Clamp(time / CoreRiseEnd, 0f, 1f);
        else if (time < CoreHoldEnd)
            strength = 1f;
        else
            strength = 1f - Mathf.Clamp((time - CoreHoldEnd) / (CoreFadeEnd - CoreHoldEnd), 0f, 1f);

        _core.SetInstanceShaderParameter("strength", EaseInQuad(strength));
        // 亮芯加粗到看得见：4px 的芯在 1080p 战斗画面里只是一条灰线。
        var coreSize = new Vector2(_coreWorldSize.X, Mathf.Max(7f, _coreWorldSize.Y * 2f));
        ConfigureQuad(_core, coreSize,
            new Vector2(_coreCenter.X * _bodyFit, (_coreCenter.Y + press * PressDepthMain) * _bodyFit),
            Mathf.Pi * 0.5f);

        // 键面瞬亮：峰值那两帧把键面推向暖白，不依赖过曝也读得出「这一下」。
        var flash = Mathf.Clamp(strength, 0f, 1f);
        foreach (var key in _keys)
            key.Slice.SetInstanceShaderParameter("flash", flash);
    }

    /// <summary>迟到影：先反向退开再追上；亮度封在实体的三成以内，不许再闪。</summary>
    private void ApplyShadow(float time)
    {
        if (time < ShadowStart)
            return;

        var appear = Mathf.Clamp((time - ShadowStart) / 0.022f, 0f, 1f);
        // 追齐用缓入：影子先明显偏开一截，再加速追上——「慢半拍」要看得出来。
        var align = EaseInQuad(Mathf.Clamp((time - ShadowStart) / (ShadowAlignEnd - ShadowStart), 0f, 1f));
        var direction = Vector2.FromAngle(_incomingAngle);
        var localOffset = (-direction * ShadowTrailWorld + new Vector2(0f, ShadowDropWorld))
                          * (1f - align) / _bodyFit;

        foreach (var track in _shadow)
        {
            track.Node.Visible = true;
            track.Node.Position = track.BasePosition + localOffset;
            track.Slice.SetInstanceShaderParameter("alpha", appear);
        }
    }

    /// <summary>抹键线：一条短竖线从一端向另一端横扫，扫过的影子按同一道锋面消隐。</summary>
    private void ApplyWipe(float time)
    {
        var wipe = Mathf.Clamp((time - WipeStart) / (WipeEnd - WipeStart), 0f, 1f);
        var frontier = Mathf.Lerp(WipeLeft, WipeRight, wipe);

        foreach (var track in _shadow)
        {
            var span = Mathf.Max(track.Right - track.Left, 0.001f);
            track.Slice.SetInstanceShaderParameter("wipe",
                Mathf.Clamp((frontier - track.Left) / span, 0f, 1f));
        }

        var active = time >= WipeStart && time < WipeEnd + 0.012f;
        _wipeLine.Visible = active;
        if (!active)
        {
            _wipeLine.SetInstanceShaderParameter("strength", 0f);
            return;
        }

        _wipeLine.SetInstanceShaderParameter("strength", Mathf.Sin(Mathf.Pi * wipe) * 0.85f);
        ConfigureQuad(_wipeLine, _wipeSize, new Vector2(frontier * _bodyFit, 0f), Mathf.Pi * 0.5f);
    }

    /// <summary>扫完之后只剩一小段低亮声纹，再散掉。</summary>
    private void ApplySliver(float time)
    {
        var fadeIn = Mathf.Clamp((time - SliverStart) / 0.035f, 0f, 1f);
        var fadeOut = 1f - Mathf.Clamp((time - (SliverEnd - 0.06f)) / 0.06f, 0f, 1f);
        var alpha = time < SliverStart ? 0f : fadeIn * fadeOut;

        _sliver.SetInstanceShaderParameter("alpha", alpha);
        var pop = Mathf.Lerp(0.72f, 1f, EaseOutCubic(fadeIn));
        _sliver.Scale = new Vector2(pop, pop);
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
