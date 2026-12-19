using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.TestSupport;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>
/// 遗忘形态的常驻月相与轨道牌影：曲库余量驱动月相，成功吞牌驱动满月。
/// 观感与状态语义见 docs/oblivion-form-vfx-design.md；实现记录见 docs/mechanic-authoring.md 12.6。
/// </summary>
/// <remarks>
/// 月面、月缘与光芒由 <c>oblivion_form_moon</c> 绘制，牌影由 <c>oblivion_form_moon_card</c> 绘制，
/// 两者都是逐帧写 instance uniform，不碰共享材质。纵深遮挡靠 <c>z_index</c>（月后牌影 &lt; 月轮 &lt; 月前牌影），
/// 因此不需要 SubViewport；节点父级是生物 <c>Visuals</c> 之前的兄弟位，整组落在角色之后。
/// </remarks>
[Tool]
public sealed partial class OblivionFormMoonVfx : Node2D
{
    public const string ScenePath = "res://ItsCrychic/scenes/vfx/oblivion_form_moon.tscn";

    /// <summary>显示槽位上限；更长的曲库只表达为「盈凸月 + 三枚」，不表达精确数量。</summary>
    private const int MaxCards = 3;

    /// <summary>月轮半径占命中框高度的比例（祥子命中框 300 → 57 px，直径 114）。</summary>
    private const float RadiusOfBounds = 0.19f;

    /// <summary>月心横向位置占命中框宽度的比例：落在肩外，整轮露出角色轮廓。</summary>
    private const float AnchorXOfBounds = 0.22f;

    /// <summary>
    /// 月心比命中框上缘再高 0.55 个月轮半径，即月面下缘只压进头顶线 0.45R（与 <c>NCreature.GetTopOfHitbox()</c> 同口径）。
    /// 高度不能用包围盒百分比：Bounds 是各皮肤按自身轮廓手摆的，比例会把不同体型的角色推到躯干里，
    /// 而这张牌可能经游戏事件落到任何角色身上。
    /// </summary>
    private const float AnchorRiseFromTop = 0.55f;

    /// <summary>月轮画布边长 / 半径：留出外辉光与三重薄月缘的位置。</summary>
    private const float MoonQuadFactor = 5.2f;

    /// <summary>牌影画布（含外侧冷光）与卡片本身的尺寸，均以月轮半径为单位。</summary>
    private const float CardQuadFactorX = 1.42f;
    private const float CardQuadFactorY = 1.70f;
    private const float CardWidthFactor = 0.684f;
    private const float CardHeightFactor = 0.965f;
    private const float CardCornerRadiusFactor = 0.056f;
    private const float CardChamferCutFactor = 0.14f;

    /// <summary>轨道 3D 半径与月轮半径之比：轨道收窄后牌影贴着月缘走，总占区不再撑出角色轮廓。</summary>
    private const float OrbitRadiusFactor = 1.9f;

    /// <summary>轨道投影短半轴 / 长半轴 = 轨道面倾角的余弦，决定纵深压缩程度。</summary>
    private const float OrbitMinorFactor = 0.356f;

    private const float OrbitTiltDegrees = -14f;

    private const float OrbitPeriod = 6.0f;
    private const float BreathPeriod = 3.2f;
    private const float BreathAmount = 0.06f;

    private const float IntroDuration = 0.45f;
    private const float DismissDuration = 0.30f;
    private const float DismissPhaseSeconds = 0.25f;
    private const float CardFadeDuration = 0.26f;
    private const float CardRefillDuration = 0.22f;
    private const float SlotFollowSpeed = 7.5f;

    private const float ConsumeDuration = 0.22f;
    /// <summary>快速模式把整条吞牌时间线压到约 0.16s。</summary>
    private const float ConsumeFastDuration = 0.16f;
    private const float ConsumeInstantDuration = 0.08f;
    private const float ConsumeSlowEnd = 0.18f;
    private const float ConsumeSlowFactor = 0.4f;
    private const float PeakRiseStart = 0.08f;
    /// <summary>吞牌前两帧先翻正：牌影从侧身转成正面，玩家先认出这是一张牌。</summary>
    private const float SwallowFaceOnFraction = 0.15f;
    /// <summary>入月沿收紧的螺旋绕进月心（弧度），不是直线平移。</summary>
    private const float SwallowSpiralTurn = 2.2f;
    private const float FillStart = 0.06f;
    private const float FillDuration = 0.10f;
    private const float PeakDecay = 0.28f;
    private const float RimBurstStart = 0.14f;
    private const float RimBurstDuration = 0.34f;
    private const float PhaseRiseSeconds = 0.14f;
    private const float PhaseFallSeconds = 0.26f;
    private const float RefillReach = 1.22f;

    /// <summary>吞牌进度到此值后，牌影改画在月轮之前（被真实遮挡）。</summary>
    private const float SwallowOcclusionStart = 0.52f;

    private const int BackCardZ = -1;
    private const int FrontCardZ = 1;

    private static readonly StringName PhaseParam = "phase";
    private static readonly StringName FaceGlowParam = "face_glow";
    private static readonly StringName SeamGlowParam = "seam_glow";
    private static readonly StringName RimFlashParam = "rim_flash";
    private static readonly StringName BurstParam = "burst";
    private static readonly StringName ContactParam = "contact";
    private static readonly StringName ContactDirParam = "contact_dir";
    private static readonly StringName FrontParam = "front";
    private static readonly StringName CardGlowParam = "glow";
    private static readonly StringName TimeParam = "time";
    private static readonly StringName LightDirParam = "light_dir";

    private readonly CardSlot[] _cards = [new(), new(), new()];
    private readonly ColorRect[] _cardNodes = new ColorRect[MaxCards];

    private ColorRect _moon = null!;
    private ColorRect _floorGlowNode = null!;
    private ColorRect _swallow = null!;
    private ShaderMaterial? _moonMaterial;
    private ShaderMaterial? _cardMaterial;

    private Func<int>? _cardCount;
    private bool _drivenExternally;
    private float _cardCountRetry;
    private NCreature? _creatureNode;
    private float _geometryCheckElapsed;
    private bool _geometryApplied;
    private float _moonRadius = 57f;
    private float _groundOffset = 214f;
    private Vector2? _stageBodySize;

    private float _time;
    private float _orbitPhase;
    private float _phase;
    private float _introElapsed = -1f;
    private float _dismissElapsed = -1f;
    private float _consumeElapsed = -1f;
    private float _consumeStartPhase;
    private float _peak;
    private float _holdGlow;
    private float _rimFlash;
    private float _rimBurst;
    private float _contact;
    private float _floorGlowLevel;
    private bool _fullHold;

    private bool _swallowActive;
    private Vector2 _swallowStart;
    private Vector2 _swallowDirection = Vector2.Left;
    private float _swallowAngle;
    private int _swallowedIndex = -1;

    private bool _previewMode;
    private const float PreviewLoop = 11.4f;
    private float _previewClock;
    private int _previewStep;
    private int _previewCount = MaxCards;

    /// <summary>勾选即重播一次演示（自动复位，便于反复触发）。</summary>
    [Export]
    public bool Play
    {
        get => false;
        set
        {
            if (value)
                BeginPreview();
        }
    }

    /// <summary>预览演示循环播放；游戏内无效。</summary>
    [Export]
    public bool LoopPreview { get; set; } = true;

    /// <summary>
    /// 游戏内由 Power 创建并挂到生物节点上；父节点取 <c>Visuals</c> 之前的兄弟位，
    /// 既保证整组在角色之后，也让月轮随角色变换自动跟随。
    /// </summary>
    public static OblivionFormMoonVfx? Create(Creature creature)
    {
        if (TestMode.IsOn)
            return null;

        if (NCombatRoom.Instance?.GetCreatureNode(creature) is not { } creatureNode)
            return null;

        var visuals = creatureNode.Visuals;
        if (visuals.GetParent() is not { } parent)
            return null;

        // 刚被移除的实例还在淡出：直接复活它，否则 0.3s 内会同时看到两个月亮。
        foreach (var child in parent.GetChildren())
        {
            if (child is OblivionFormMoonVfx { _dismissElapsed: >= 0f } reviving)
            {
                reviving._dismissElapsed = -1f;
                reviving._creatureNode = creatureNode;
                return reviving;
            }
        }

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<OblivionFormMoonVfx>();
        vfx._drivenExternally = true;
        parent.AddChildSafely(vfx);
        parent.MoveChildSafely(vfx, visuals.GetIndex());
        vfx.ZAsRelative = visuals.ZAsRelative;
        vfx.ZIndex = visuals.ZIndex;
        vfx.PlaceByCreature(creatureNode);
        return vfx;
    }

    /// <summary>舞台预览按目标命中框高度换算月轮半径，不依赖生物节点。</summary>
    internal void ConfigureStage(Vector2 bodySize) => _stageBodySize = bodySize;

    /// <summary>注入曲库余量读取器；每帧读取，加牌/减牌因此无需额外事件。</summary>
    public void Bind(Func<int> cardCount) => _cardCount = cardCount;

    /// <summary>初次施加：暗月显现，并按当前曲库余量展开到对应月相。</summary>
    public void PlayIntro()
    {
        _introElapsed = 0f;
        _dismissElapsed = -1f;
        _phase = 0f;
        _fullHold = false;
        _swallowActive = false;
        _consumeElapsed = -1f;
        _swallowedIndex = -1;
        foreach (var card in _cards)
        {
            card.Presence = 0f;
            card.Swallowed = false;
        }
    }

    /// <summary>重复施加：只让月缘轻亮，不新建月亮、不重播入场。</summary>
    public void FlashRim() => _rimFlash = 1f;

    /// <summary>成功消耗曲库牌：一枚牌影入月、月相圆满，并保持到该攻击牌结算结束。</summary>
    public void PlayConsume()
    {
        if (_introElapsed < 0f || _dismissElapsed >= 0f)
            return;

        var index = FindFrontCardIndex();
        if (index < 0)
        {
            // 没有可见牌影时不播吞牌与满月，空库攻击不得给出 3 倍窗口的假象。
            _fullHold = false;
            return;
        }

        if (_swallowedIndex >= 0)
            _cards[_swallowedIndex].Swallowed = false;

        var slot = _cards[index];
        var angle = _orbitPhase + slot.Angle;
        _swallowActive = true;
        _swallowStart = OrbitPoint(angle);
        _swallowAngle = angle;
        _swallowDirection = _swallowStart.LengthSquared() > 1f ? _swallowStart.Normalized() : Vector2.Left;
        _swallowedIndex = index;
        slot.Alive = false;
        slot.Swallowed = true;
        slot.PresenceTarget = 0f;

        _consumeStartPhase = _phase;
        _consumeElapsed = 0f;
        _contact = 1f;
        _fullHold = true;
    }

    /// <summary>攻击牌结算结束：满月按当前曲库余量落相。</summary>
    public void SettleAfterPlay()
    {
        if (_dismissElapsed >= 0f)
            return;

        _fullHold = false;
    }

    /// <summary>Power 移除：牌影不再离轨，月轮退成朔月并淡出。</summary>
    public void Dismiss()
    {
        if (_dismissElapsed >= 0f)
            return;

        _dismissElapsed = 0f;
        _fullHold = false;
        _swallowActive = false;
    }

    public override void _Ready()
    {
        _moon = GetNode<ColorRect>("Moon");
        _floorGlowNode = GetNode<ColorRect>("FloorGlow");
        _swallow = GetNode<ColorRect>("Swallow");
        for (var i = 0; i < _cardNodes.Length; i++)
            _cardNodes[i] = GetNode<ColorRect>($"Card{i}");

        _moonMaterial = _moon.Material as ShaderMaterial;
        _cardMaterial = _cardNodes[0].Material as ShaderMaterial;

        if (Engine.IsEditorHint())
            return;

        _swallow.Visible = false;
        _floorGlowNode.Visible = false;
        ApplyGeometry(_moonRadius);
        if (_stageBodySize is { } stageSize)
        {
            var radius = Mathf.Clamp(stageSize.Y * RadiusOfBounds, 36f, 72f);
            ApplyGeometry(radius);
        }

        // 游戏内由 Power 注入驱动；未被注入（F6 预览或舞台场景）时自行演示。
        if (!_drivenExternally)
            CallDeferred(nameof(BeginPreview));
    }

    public override void _Process(double delta)
    {
        var dt = (float)delta;
        if (!_previewMode && !VfxPreviewSupport.ShouldContinuePlayback(this))
        {
            // 战斗结束时先低亮收束再回收，不能在这一帧直接抹掉。
            Dismiss();
            _dismissElapsed += dt;
            _phase = Mathf.MoveToward(_phase, 0f, dt / DismissPhaseSeconds);
            ApplyAppearance();
            UpdateVisuals();
            if (_dismissElapsed >= DismissDuration && VfxPreviewSupport.ShouldSelfFree(this))
                this.QueueFreeSafely();
            return;
        }

        _time += dt;
        if (_previewMode)
            UpdatePreview(dt);

        _geometryCheckElapsed += dt;
        if (_geometryCheckElapsed >= 0.5f)
        {
            // 命中框可能在本能力存续期间变化（换皮肤 / 变大体型），几何不能只在创建时算一次。
            _geometryCheckElapsed = 0f;
            if (_creatureNode != null && IsInstanceValid(_creatureNode))
                PlaceByCreature(_creatureNode);
        }

        UpdateLifecycle(dt);
        UpdateCards(dt);
        UpdateConsume(dt);
        UpdatePhase(dt);
        UpdateTimers(dt);
        AdvanceOrbit(dt);
        ApplyAppearance();
        UpdateVisuals();
    }

    private void PlaceByCreature(NCreature creatureNode)
    {
        _creatureNode = creatureNode;
        var bounds = creatureNode.Hitbox;
        var size = bounds.Size;
        var origin = bounds.Position;
        if (size.X <= 0f || size.Y <= 0f)
            return;

        var radius = Mathf.Clamp(size.Y * RadiusOfBounds, 36f, 72f);
        ApplyGeometry(radius);
        var anchor = new Vector2(
            origin.X + size.X * AnchorXOfBounds,
            origin.Y - radius * AnchorRiseFromTop);
        Position = anchor;
        _groundOffset = -anchor.Y;
    }

    /// <summary>画布尺寸与 shader 的像素口径必须成对写入，只改一边会让形状按旧尺度绘制。</summary>
    private void ApplyGeometry(float radius)
    {
        _moonRadius = radius;
        _geometryApplied = true;

        var moonQuad = new Vector2(radius * MoonQuadFactor, radius * MoonQuadFactor);
        SetQuad(_moon, moonQuad);
        if (_moonMaterial != null)
        {
            _moonMaterial.SetShaderParameter("quad_size", moonQuad);
            _moonMaterial.SetShaderParameter("radius_px", radius);
        }

        var cardQuad = new Vector2(radius * CardQuadFactorX, radius * CardQuadFactorY);
        foreach (var card in _cardNodes)
            SetQuad(card, cardQuad);
        SetQuad(_swallow, cardQuad);
        if (_cardMaterial != null)
        {
            _cardMaterial.SetShaderParameter("quad_size", cardQuad);
            _cardMaterial.SetShaderParameter("card_size",
                new Vector2(radius * CardWidthFactor, radius * CardHeightFactor));
            _cardMaterial.SetShaderParameter("corner_radius", radius * CardCornerRadiusFactor);
            _cardMaterial.SetShaderParameter("chamfer_cut", radius * CardChamferCutFactor);
        }

        SetQuad(_floorGlowNode, new Vector2(radius * 3.6f, radius * 1.3f));
    }

    private static void SetQuad(ColorRect node, Vector2 size)
    {
        node.Size = size;
        node.PivotOffset = size * 0.5f;
    }

    private void BeginPreview()
    {
        if (!IsNodeReady())
            return;

        VfxPreviewSupport.CenterForPreview(this);
        _previewMode = true;
        _previewClock = 0f;
        _previewStep = 0;
        _previewCount = MaxCards;
        _rimFlash = 0f;
        PlayIntro();
    }

    /// <summary>预览脚本：曲库减少、成功吞牌、空库三种状态轮流演示。</summary>
    private void UpdatePreview(float dt)
    {
        _previewClock += dt;
        while (_previewStep < PreviewScript.Length && _previewClock >= PreviewScript[_previewStep].Time)
        {
            var step = PreviewScript[_previewStep++];
            switch (step.Action)
            {
                case PreviewAction.Count:
                    _previewCount = step.Count;
                    break;
                case PreviewAction.Consume:
                    if (_previewCount > 0)
                    {
                        _previewCount--;
                        PlayConsume();
                    }

                    break;
                case PreviewAction.Settle:
                    SettleAfterPlay();
                    break;
            }
        }

        if (_previewStep >= PreviewScript.Length && LoopPreview && _previewClock >= PreviewLoop)
            BeginPreview();
    }

    private void UpdateLifecycle(float dt)
    {
        if (_dismissElapsed >= 0f)
        {
            _dismissElapsed += dt;
            if (!VfxPreviewSupport.IsPreviewRun(this) && _dismissElapsed >= DismissDuration &&
                VfxPreviewSupport.ShouldSelfFree(this))
                this.QueueFreeSafely();
            return;
        }

        if (_introElapsed >= 0f)
            _introElapsed = Mathf.Min(_introElapsed + dt, IntroDuration);
    }

    private void UpdateCards(float dt)
    {
        var visible = _dismissElapsed >= 0f ? 0 : Mathf.Clamp(ReadCardCount(), 0, MaxCards);

        var alive = 0;
        foreach (var card in _cards)
        {
            if (card.Alive)
                alive++;
        }

        // 一枚入月后由新牌影补位；曲库减少时多余的牌影淡出。
        for (var i = 0; i < _cards.Length && alive < visible; i++)
        {
            var card = _cards[i];
            if (card.Alive || card.Swallowed)
                continue;
            card.Alive = true;
            card.PresenceTarget = 1f;
            card.Refill = 1f;
            card.Presence = 0f;
            alive++;
        }

        for (var i = _cards.Length - 1; i >= 0 && alive > visible; i--)
        {
            var card = _cards[i];
            if (!card.Alive)
                continue;
            card.Alive = false;
            card.PresenceTarget = 0f;
            alive--;
        }

        var slotCount = 0;
        foreach (var card in _cards)
        {
            if (card.Alive)
                slotCount++;
        }

        var slot = 0;
        foreach (var card in _cards)
        {
            if (card.Alive)
            {
                card.TargetAngle = Mathf.Tau * slot / Mathf.Max(1, slotCount);
                card.IntroGate = 0.10f + 0.08f * slot;
                slot++;
            }

            card.Angle = Mathf.LerpAngle(card.Angle, card.TargetAngle, 1f - Mathf.Exp(-SlotFollowSpeed * dt));
            card.Refill = Mathf.MoveToward(card.Refill, 0f, dt / CardRefillDuration);

            // 牌影按各自门限依次淡入，避免三枚同时弹出。
            var introReady = _introElapsed < 0f || _introElapsed >= card.IntroGate ? 1f : 0f;
            var target = card.PresenceTarget * introReady;
            card.Presence = Mathf.MoveToward(card.Presence, target, dt / CardFadeDuration);
        }
    }

    private void UpdateConsume(float dt)
    {
        if (_consumeElapsed < 0f)
            return;

        // 快速模式按速率推进整条时间线：阈值与吞牌一起压缩，不会出现「峰值晚于入月」。
        _consumeElapsed += dt * ConsumeRate;
        if (_consumeElapsed >= PeakRiseStart && _consumeElapsed < RimBurstStart)
            _peak = Mathf.Max(_peak, (_consumeElapsed - PeakRiseStart) / (RimBurstStart - PeakRiseStart));

        if (_consumeElapsed >= RimBurstStart && _rimBurst <= 0f)
        {
            _rimBurst = 1f;
            _peak = 1f;
        }

        if (_consumeElapsed < ConsumeDuration)
            return;

        _consumeElapsed = -1f;
        _swallowActive = false;
        if (_swallowedIndex >= 0)
        {
            _cards[_swallowedIndex].Swallowed = false;
            _swallowedIndex = -1;
        }
    }

    private void UpdatePhase(float dt)
    {
        if (_dismissElapsed >= 0f)
        {
            // 退场先退回朔月：只淡出的话月相会停在最后一帧，与「曲库尽则月暗」不符。
            _phase = Mathf.MoveToward(_phase, 0f, dt / DismissPhaseSeconds);
            return;
        }

        if (_consumeElapsed >= 0f)
        {
            if (_consumeElapsed < FillStart)
                return;
            // 填月必须与吞牌时间线对齐，否则「牌影入月」与「月面填亮」会脱拍。
            var fill = Mathf.Clamp((_consumeElapsed - FillStart) / FillDuration, 0f, 1f);
            _phase = Mathf.Lerp(_consumeStartPhase, 1f, EaseOutCubic(fill));
            return;
        }

        var target = _fullHold ? 1f : PhaseForCount(Mathf.Clamp(ReadCardCount(), 0, MaxCards));
        var speed = target > _phase ? dt / PhaseRiseSeconds : dt / PhaseFallSeconds;
        _phase = Mathf.MoveToward(_phase, target, speed);
    }

    private void UpdateTimers(float dt)
    {
        _cardCountRetry = Mathf.Max(0f, _cardCountRetry - dt);
        _peak = Mathf.MoveToward(_peak, 0f, dt / PeakDecay);
        _rimFlash = Mathf.MoveToward(_rimFlash, 0f, dt / 0.30f);
        _contact = Mathf.MoveToward(_contact, 0f, dt / 0.18f);
        _rimBurst = Mathf.MoveToward(_rimBurst, 0f, dt / RimBurstDuration);
        _holdGlow = Mathf.MoveToward(_holdGlow, _fullHold ? 1f : 0f, dt / 0.16f);
        _floorGlowLevel = Mathf.MoveToward(_floorGlowLevel, _fullHold ? 1f : 0f, dt / 0.18f);
    }

    private void AdvanceOrbit(float dt)
    {
        var slow = _consumeElapsed >= 0f && _consumeElapsed < ConsumeSlowEnd ? ConsumeSlowFactor : 1f;
        _orbitPhase = Mathf.PosMod(_orbitPhase + Mathf.Tau / OrbitPeriod * dt * slow, Mathf.Tau);
    }

    private void ApplyAppearance()
    {
        var appear = _dismissElapsed >= 0f
            ? 1f - Mathf.Clamp(_dismissElapsed / DismissDuration, 0f, 1f)
            : 1f;
        var grow = _introElapsed >= 0f ? EaseOutCubic(Mathf.Clamp(_introElapsed / IntroDuration, 0f, 1f)) : 1f;

        Scale = Vector2.One * Mathf.Lerp(0.55f, 1f, grow);
        Modulate = new Color(1f, 1f, 1f, appear);
        Visible = appear > 0.004f;
    }

    private void UpdateVisuals()
    {
        if (!_geometryApplied)
            ApplyGeometry(_moonRadius);

        UpdateMoonVisual();
        UpdateCardVisuals();
        UpdateSwallowVisual();
        UpdateFloorGlowVisual();
    }

    private void UpdateMoonVisual()
    {
        var breathe = 1f + BreathAmount * Mathf.Sin(_time * Mathf.Tau / BreathPeriod);
        var faceGlow = Mathf.Min(1.40f, 0.96f * breathe * (1f + 0.10f * _holdGlow + 0.16f * _peak));

        SetInstance(_moon, PhaseParam, Mathf.Clamp(_phase, 0f, 1f));
        SetInstance(_moon, FaceGlowParam, faceGlow);
        SetInstance(_moon, SeamGlowParam,
            Mathf.Clamp(Mathf.Max(_peak, _holdGlow * 0.6f) + _contact * 0.5f, 0f, 1f));
        SetInstance(_moon, RimFlashParam, _rimFlash);
        SetInstance(_moon, BurstParam, _rimBurst);
        SetInstance(_moon, ContactParam, _contact);
        SetInstance(_moon, TimeParam, _time);
        if (_swallowActive || _contact > 0.001f)
            SetInstance(_moon, ContactDirParam, _swallowDirection);
    }

    private void UpdateCardVisuals()
    {
        for (var i = 0; i < _cards.Length; i++)
        {
            var card = _cards[i];
            var node = _cardNodes[i];
            if (!card.Alive || card.Presence <= 0.004f)
            {
                node.Visible = false;
                continue;
            }

            var angle = _orbitPhase + card.Angle;
            var depth = Mathf.Sin(angle);
            var position = OrbitPoint(angle);
            var scale = CardScale(depth);

            // 补位牌影从轨道外侧淡入：位移与缩放一起回收，才读得成「新牌影补入槽位」。
            if (card.Refill > 0.001f)
            {
                var ease = EaseOutCubic(1f - card.Refill);
                position *= Mathf.Lerp(RefillReach, 1f, ease);
                scale *= Mathf.Lerp(0.72f, 1f, ease);
            }

            var squash = 1f - 0.34f * Mathf.Abs(Mathf.Cos(angle));
            var rotation = Mathf.DegToRad(OrbitTiltDegrees) * 0.65f + 0.10f * Mathf.Sin(angle);
            PlaceCard(node, position, rotation, new Vector2(scale * squash, scale),
                card.Presence, (depth + 1f) * 0.5f, depth < 0f ? BackCardZ : FrontCardZ, 0f);
        }
    }

    private void UpdateSwallowVisual()
    {
        if (!_swallowActive)
        {
            _swallow.Visible = false;
            return;
        }

        var progress = ConsumeProgress;
        var linear = EaseInQuad(progress);
        var narrow = Mathf.Lerp(1f - 0.34f * Mathf.Abs(Mathf.Cos(_swallowAngle)), 1f,
            Mathf.Clamp(progress / SwallowFaceOnFraction, 0f, 1f));
        var reach = Mathf.Lerp(1f, 0.22f / OrbitRadiusFactor, linear);
        var position = OrbitPoint(_swallowAngle + SwallowSpiralTurn * linear) * reach;

        var fade = 1f - Mathf.Clamp((progress - 0.62f) / 0.38f, 0f, 1f);
        var scale = CardScale(Mathf.Sin(_swallowAngle)) * Mathf.Lerp(1f, 1.12f, Mathf.Sin(progress * Mathf.Pi));

        PlaceCard(_swallow, position, Mathf.DegToRad(OrbitTiltDegrees) * 0.65f,
            new Vector2(scale * narrow, scale), Mathf.Max(fade, 0.05f), 1f,
            progress > SwallowOcclusionStart ? BackCardZ : FrontCardZ, 0.5f + 0.5f * (1f - progress));
    }

    private void UpdateFloorGlowVisual()
    {
        var visible = _floorGlowLevel > 0.01f;
        _floorGlowNode.Visible = visible;
        if (!visible)
            return;

        var size = _floorGlowNode.Size;
        _floorGlowNode.Position = new Vector2(-size.X * 0.5f, _groundOffset - size.Y * 0.5f);
        _floorGlowNode.Modulate = new Color(1f, 1f, 1f, _floorGlowLevel * 0.55f);
    }

    private void PlaceCard(ColorRect node, Vector2 center, float rotation, Vector2 scale, float alpha, float front,
        int zIndex, float glow)
    {
        var half = node.Size * 0.5f;
        node.Visible = true;
        node.PivotOffset = half;
        node.Position = center - half;
        node.Rotation = rotation;
        node.Scale = scale;
        node.Modulate = new Color(1f, 1f, 1f, Mathf.Clamp(alpha, 0f, 1f));
        node.ZIndex = zIndex;

        // 月轮是牌影唯一的光源：把「指向月亮」的方向换算到卡片局部空间，边缘受光才对得上。
        var light = center.LengthSquared() > 1f ? (-center).Rotated(-rotation).Normalized() : Vector2.Left;

        SetInstance(node, FrontParam, Mathf.Clamp(front, 0f, 1f));
        SetInstance(node, CardGlowParam, Mathf.Clamp(glow, 0f, 1f));
        SetInstance(node, TimeParam, _time);
        SetInstance(node, LightDirParam, light);
    }

    /// <summary>instance uniform 逐实例生效，不写共享材质，编辑器里也不会把场景标记为已修改。</summary>
    private static void SetInstance(CanvasItem node, StringName name, Variant value)
    {
        if (node.IsInsideTree())
            node.SetInstanceShaderParameter(name, value);
    }

    private int ReadCardCount()
    {
        if (_cardCount == null)
            return _previewCount;

        // 上次读取抛过异常：先按空库显示，半秒后再试，不因一次失败整场战斗都停在朔月。
        if (_cardCountRetry > 0f)
            return 0;

        try
        {
            return _cardCount();
        }
        catch (Exception)
        {
            _cardCountRetry = 0.5f;
            return 0;
        }
    }

    private static float PhaseForCount(int count) => count switch
    {
        0 => 0f,
        1 => 0.25f,
        2 => 0.5f,
        _ => 0.75f,
    };

    private int FindFrontCardIndex()
    {
        var best = -1;
        var bestDepth = float.MinValue;
        for (var i = 0; i < _cards.Length; i++)
        {
            var card = _cards[i];
            if (!card.Alive || card.Presence <= 0f)
                continue;
            var depth = Mathf.Sin(_orbitPhase + card.Angle);
            if (depth <= bestDepth)
                continue;
            bestDepth = depth;
            best = i;
        }

        return best;
    }

    private float ConsumeProgress =>
        _consumeElapsed < 0f ? 0f : Mathf.Clamp(_consumeElapsed / ConsumeDuration, 0f, 1f);

    private static float ConsumeRate => ConsumeDuration / ConsumeSeconds;

    private static float ConsumeSeconds =>
        IsInstantMode ? ConsumeInstantDuration : IsFastMode ? ConsumeFastDuration : ConsumeDuration;

    private static FastModeType? CurrentFastMode => SaveManager.Instance?.PrefsSave?.FastMode;

    private static bool IsFastMode => CurrentFastMode == FastModeType.Fast;

    private static bool IsInstantMode => CurrentFastMode == FastModeType.Instant;

    private Vector2 OrbitPoint(float angle)
    {
        var orbitRadius = _moonRadius * OrbitRadiusFactor;
        var point = new Vector2(orbitRadius * Mathf.Cos(angle), orbitRadius * OrbitMinorFactor * Mathf.Sin(angle));
        return point.Rotated(Mathf.DegToRad(OrbitTiltDegrees));
    }

    private static float CardScale(float depth) => 0.71f + 0.41f * ((depth + 1f) * 0.5f);

    private static float EaseOutCubic(float t)
    {
        var inverse = 1f - Mathf.Clamp(t, 0f, 1f);
        return 1f - inverse * inverse * inverse;
    }

    private static float EaseInQuad(float t)
    {
        var clamped = Mathf.Clamp(t, 0f, 1f);
        return clamped * clamped;
    }

    private enum PreviewAction
    {
        Count,
        Consume,
        Settle,
    }

    private static readonly (float Time, PreviewAction Action, int Count)[] PreviewScript =
    [
        (0.15f, PreviewAction.Count, MaxCards),
        (2.10f, PreviewAction.Consume, 0),
        (2.95f, PreviewAction.Settle, 0),
        (3.90f, PreviewAction.Consume, 0),
        (4.75f, PreviewAction.Settle, 0),
        (6.00f, PreviewAction.Consume, 0),
        (6.85f, PreviewAction.Settle, 0),
        (8.00f, PreviewAction.Consume, 0),
        (8.85f, PreviewAction.Settle, 0),
        (9.80f, PreviewAction.Count, MaxCards),
    ];

    private sealed class CardSlot
    {
        public float Angle;
        public float TargetAngle;
        public float Presence;
        public float PresenceTarget;
        public float Refill;
        public float IntroGate;
        public bool Alive;
        public bool Swallowed;
    }
}
