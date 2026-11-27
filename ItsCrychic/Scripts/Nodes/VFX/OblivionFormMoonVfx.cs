using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>
/// 遗忘形态的常驻月相与轨道牌影：曲库余量驱动月相，成功吞牌驱动满月。
/// 观感与状态语义见 docs/oblivion-form-vfx-design.md。
/// </summary>
/// <remarks>
/// 图形全部由 <see cref="_Draw" /> 程序化绘制，靠绘制顺序（月后牌影 → 月轮 → 月前牌影）实现纵深遮挡，
/// 不需要贴图与 SubViewport；节点父级是生物 <c>Visuals</c> 之前的兄弟位，整组落在角色之后。
/// </remarks>
[Tool]
public sealed partial class OblivionFormMoonVfx : Node2D
{
    public const string ScenePath = "res://ItsCrychic/scenes/vfx/oblivion_form_moon.tscn";

    /// <summary>显示槽位上限；更长的曲库只表达为「盈凸月 + 三枚」，不表达精确数量。</summary>
    private const int MaxCards = 3;

    /// <summary>月轮半径占生物包围盒高度的比例（祥子包围盒 300 → 35 px，即设计书的 70 px 直径）。</summary>
    private const float RadiusOfBounds = 0.1167f;

    /// <summary>月轮中心在包围盒内的相对位置：肩后上方，避开头部轮廓。</summary>
    private const float AnchorXOfBounds = 0.13f;
    private const float AnchorYOfBounds = 0.22f;

    /// <summary>轨道 3D 半径与月轮半径之比（对应设计书 180×64 px 投影）。</summary>
    private const float OrbitRadiusFactor = 2.571f;

    /// <summary>轨道投影短半轴 / 长半轴 = 轨道面倾角的余弦，决定纵深压缩程度。</summary>
    private const float OrbitMinorFactor = 0.356f;

    private const float OrbitTiltDegrees = -14f;

    private const float CardWidthFactor = 0.686f;
    private const float CardHeightFactor = 0.971f;

    private const float OrbitPeriod = 6.0f;
    private const float BreathPeriod = 3.2f;
    private const float BreathAmount = 0.08f;

    private const float IntroDuration = 0.45f;
    private const float DismissDuration = 0.30f;
    private const float CardFadeDuration = 0.26f;
    private const float CardRefillDuration = 0.22f;
    private const float SlotFollowSpeed = 7.5f;

    private const float ConsumeDuration = 0.22f;
    private const float ConsumeSlowEnd = 0.18f;
    private const float ConsumeSlowFactor = 0.4f;
    private const float FillStart = 0.06f;
    private const float FillDuration = 0.10f;
    private const float PeakDecay = 0.28f;
    private const float RimBurstStart = 0.14f;
    private const float RimBurstDuration = 0.34f;
    private const float PhaseRiseSeconds = 0.14f;
    private const float PhaseFallSeconds = 0.26f;
    private const float RefillReach = 1.22f;

    /// <summary>吞牌进度到此值后，牌影改画在月盘之前（被真实遮挡）。</summary>
    private const float SwallowOcclusionStart = 0.52f;

    private static readonly Color PlateColor = new("#130511");
    private static readonly Color FaceColor = new("#B3F2FD");
    private static readonly Color CrimsonColor = new("#B0189C");
    private static readonly Color TriggerColor = new("#E887DE");
    private static readonly Color CardTintColor = new("#7799CC");
    private static readonly Color ContactColor = new("#FEFDFE");

    private static readonly float[] SeamAngles = [-2.18f, -0.92f, 0.48f];

    private static readonly (float Factor, float AlphaScale)[] HaloLayers =
    [
        (1.02f, 1.00f), (1.06f, 0.62f), (1.12f, 0.34f), (1.20f, 0.16f),
    ];

    private const int LitSamples = 36;

    private readonly CardSlot[] _cards = [new(), new(), new()];
    private readonly Vector2[] _litCore = new Vector2[(LitSamples + 1) * 2];
    private readonly Vector2[] _litSoft = new Vector2[(LitSamples + 1) * 2];
    private readonly Vector2[] _litFaint = new Vector2[(LitSamples + 1) * 2];
    private readonly Vector2[] _cardPoints = new Vector2[6];
    private readonly Vector2[] _cardOutline = new Vector2[7];
    private readonly Vector2[] _seamPoints = new Vector2[5];

    private Func<int>? _cardCount;
    private bool _drivenExternally;
    private bool _cardCountFailed;
    private float _moonRadius = 35f;
    private float _groundOffset = 220f;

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
    private float _floorGlow;
    private bool _fullHold;

    private bool _swallowActive;
    private Vector2 _swallowStart;
    private float _swallowAngle;
    private float _swallowAlpha;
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

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<OblivionFormMoonVfx>();
        vfx._drivenExternally = true;
        parent.AddChildSafely(vfx);
        parent.MoveChildSafely(vfx, visuals.GetIndex());
        vfx.ZAsRelative = visuals.ZAsRelative;
        vfx.ZIndex = visuals.ZIndex;
        vfx.PlaceByCreature(creatureNode);
        return vfx;
    }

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
        _swallowAlpha = CardAlpha(Mathf.Sin(angle)) * slot.Presence;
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
        // 游戏内由 Power 注入驱动；未被注入（F6 预览或舞台场景）时自行演示。
        if (!_drivenExternally && VfxPreviewSupport.AutoPlayOnReady)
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
            ApplyAppearance();
            QueueRedraw();
            if (_dismissElapsed >= DismissDuration && VfxPreviewSupport.ShouldSelfFree(this))
                this.QueueFreeSafely();
            return;
        }

        _time += dt;
        if (_previewMode)
            UpdatePreview(dt);

        UpdateLifecycle(dt);
        UpdateCards(dt);
        UpdateConsume(dt);
        UpdatePhase(dt);
        UpdateTimers(dt);
        AdvanceOrbit(dt);
        ApplyAppearance();
        QueueRedraw();
    }

    private void PlaceByCreature(NCreature creatureNode)
    {
        var bounds = creatureNode.Hitbox;
        var size = bounds.Size;
        var origin = bounds.Position;
        if (size.X <= 0f || size.Y <= 0f)
            return;

        _moonRadius = Mathf.Clamp(size.Y * RadiusOfBounds, 24f, 46f);
        var anchor = new Vector2(
            origin.X + size.X * AnchorXOfBounds,
            origin.Y + size.Y * AnchorYOfBounds);
        Position = anchor;
        _groundOffset = -anchor.Y;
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

        _consumeElapsed += dt;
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
        _peak = Mathf.MoveToward(_peak, 0f, dt / PeakDecay);
        _rimFlash = Mathf.MoveToward(_rimFlash, 0f, dt / 0.30f);
        _contact = Mathf.MoveToward(_contact, 0f, dt / 0.18f);
        _rimBurst = Mathf.MoveToward(_rimBurst, 0f, dt / RimBurstDuration);
        _holdGlow = Mathf.MoveToward(_holdGlow, _fullHold ? 1f : 0f, dt / 0.16f);
        _floorGlow = Mathf.MoveToward(_floorGlow, _fullHold ? 1f : 0f, dt / 0.18f);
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

    private int ReadCardCount()
    {
        if (_cardCount == null || _cardCountFailed)
            return _previewCount;

        try
        {
            return _cardCount();
        }
        catch (Exception)
        {
            // 曲库尚未注册时不必逐帧重试，直接按空库显示朔月。
            _cardCountFailed = true;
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

    private Vector2 OrbitPoint(float angle)
    {
        var orbitRadius = _moonRadius * OrbitRadiusFactor;
        var point = new Vector2(orbitRadius * Mathf.Cos(angle), orbitRadius * OrbitMinorFactor * Mathf.Sin(angle));
        return point.Rotated(Mathf.DegToRad(OrbitTiltDegrees));
    }

    private static float CardScale(float depth) => 0.71f + 0.41f * ((depth + 1f) * 0.5f);

    private static float CardAlpha(float depth) => 0.22f + 0.44f * ((depth + 1f) * 0.5f);

    public override void _Draw()
    {
        var radius = _moonRadius;

        foreach (var card in _cards)
        {
            if (!card.Alive || card.Presence <= 0.004f)
                continue;
            var angle = _orbitPhase + card.Angle;
            if (Mathf.Sin(angle) < 0f)
                DrawOrbitCard(card, angle, radius);
        }

        // 越过月缘后改画在月盘之前，让「被吞没」是真的遮挡而不是淡出。
        if (_swallowActive && ConsumeProgress > SwallowOcclusionStart)
            DrawSwallowCard(radius);

        DrawMoon(radius);

        foreach (var card in _cards)
        {
            if (!card.Alive || card.Presence <= 0.004f)
                continue;
            var angle = _orbitPhase + card.Angle;
            if (Mathf.Sin(angle) >= 0f)
                DrawOrbitCard(card, angle, radius);
        }

        if (_swallowActive && ConsumeProgress <= SwallowOcclusionStart)
            DrawSwallowCard(radius);

        DrawFloorGlow(radius);

        if (_contact > 0.01f)
            DrawContactLine(radius);

        if (_rimBurst > 0.01f)
            DrawRimBurst(radius);
    }

    private void DrawOrbitCard(CardSlot card, float angle, float radius)
    {
        var depth = Mathf.Sin(angle);
        var presence = card.Presence;
        var position = OrbitPoint(angle);
        var scale = CardScale(depth);

        // 补位牌影从轨道外侧淡入：位移与缩放一起回收，才读得成「新牌影补入槽位」。
        if (card.Refill > 0.001f)
        {
            var ease = EaseOutCubic(1f - card.Refill);
            position *= Mathf.Lerp(RefillReach, 1f, ease);
            scale *= Mathf.Lerp(0.72f, 1f, ease);
        }

        var width = CardWidthFactor * radius * scale * (1f - 0.34f * Mathf.Abs(Mathf.Cos(angle)));
        var height = CardHeightFactor * radius * scale;
        var rotation = Mathf.DegToRad(OrbitTiltDegrees) * 0.65f + 0.10f * Mathf.Sin(angle);
        var depthFactor = (depth + 1f) * 0.5f;

        var fill = CardTintColor with { A = (0.17f + 0.17f * depthFactor) * presence };
        var outline = new Color(CardTintColor.Lerp(FaceColor, depthFactor),
            (0.34f + 0.44f * depthFactor) * presence);

        DrawCardShape(position, width, height, rotation, fill, outline, presence, depthFactor);
    }

    private void DrawCardShape(Vector2 center, float width, float height, float rotation, Color fill, Color outline,
        float detail, float depthFactor)
    {
        if (width < 1.2f || height < 1.2f)
            return;

        var halfWidth = width * 0.5f;
        var halfHeight = height * 0.5f;
        var chamfer = Mathf.Min(width, height) * 0.24f;

        _cardPoints[0] = new Vector2(-halfWidth, -halfHeight);
        _cardPoints[1] = new Vector2(halfWidth - chamfer, -halfHeight);
        _cardPoints[2] = new Vector2(halfWidth, -halfHeight + chamfer);
        _cardPoints[3] = new Vector2(halfWidth, halfHeight);
        _cardPoints[4] = new Vector2(-halfWidth + chamfer, halfHeight);
        _cardPoints[5] = new Vector2(-halfWidth, halfHeight - chamfer);

        for (var i = 0; i < _cardPoints.Length; i++)
            _cardPoints[i] = center + _cardPoints[i].Rotated(rotation);

        for (var i = 0; i < _cardPoints.Length; i++)
            _cardOutline[i] = _cardPoints[i];

        _cardOutline[_cardPoints.Length] = _cardPoints[0];

        DrawColoredPolygon(_cardPoints, fill);
        DrawPolyline(_cardOutline, outline, 0.85f, true);

        // 紫红细边只属于月前牌影，充当角色识别色，不铺满整张牌。
        if (depthFactor > 0.62f && detail > 0.01f)
        {
            var accent = new Color(CrimsonColor, 0.34f * detail * (depthFactor - 0.62f) / 0.38f);
            var from = center + new Vector2(-halfWidth * 0.52f, halfHeight).Rotated(rotation);
            var to = center + new Vector2(halfWidth * 0.62f, halfHeight).Rotated(rotation);
            DrawLine(from, to, accent, 1.1f, true);
        }

        if (depthFactor > 0.45f && detail > 0.01f)
        {
            var seamFrom = center + new Vector2(-halfWidth * 0.42f, -halfHeight * 0.20f).Rotated(rotation);
            var seamTo = center + new Vector2(halfWidth * 0.42f, -halfHeight * 0.20f).Rotated(rotation);
            DrawLine(seamFrom, seamTo, new Color(FaceColor, 0.26f * detail), 0.8f, true);
        }
    }

    private void DrawSwallowCard(float radius)
    {
        var progress = Mathf.Clamp(_consumeElapsed / ConsumeDuration, 0f, 1f);
        var linear = EaseInQuad(progress);
        var direction = _swallowStart.LengthSquared() > 1f ? _swallowStart.Normalized() : new Vector2(0f, -1f);
        var edge = direction * (radius * 0.92f);
        var end = -direction * (radius * 0.22f);
        var control = _swallowStart.Lerp(edge, 0.6f) + new Vector2(-direction.Y, direction.X) * (radius * 0.26f);
        var position = Bezier(_swallowStart, control, end, linear);

        var fade = 1f - Mathf.Clamp((progress - 0.62f) / 0.38f, 0f, 1f);
        var scale = CardScale(Mathf.Sin(_swallowAngle)) * Mathf.Lerp(1.08f, 1.22f, Mathf.Sin(progress * Mathf.Pi));
        var width = CardWidthFactor * radius * scale * Mathf.Lerp(1f, 0.07f, linear);
        var height = CardHeightFactor * radius * scale * Mathf.Lerp(1f, 0.84f, progress);
        var alpha = _swallowAlpha * Mathf.Max(fade, 0.05f);

        var fill = new Color(0.16f, 0.32f, 0.40f, 0.70f * alpha);
        var outline = new Color(FaceColor, Mathf.Min(1f, alpha * 1.2f));
        DrawCardShape(position, width, height, Mathf.DegToRad(OrbitTiltDegrees) * 0.65f, fill, outline, alpha, 1f);
    }

    private void DrawMoon(float radius)
    {
        var breathe = 1f + BreathAmount * Mathf.Sin(_time * Mathf.Tau / BreathPeriod);
        var phase = Mathf.Clamp(_phase, 0f, 1f);

        // 外圈柔光只把月轮从亮背景里托起来，不参与月相表达。
        var halo = 0.042f * breathe * (1f + 0.6f * _peak);
        foreach (var (factor, alphaScale) in HaloLayers)
            DrawCircle(Vector2.Zero, radius * factor, new Color(FaceColor, halo * alphaScale));

        DrawCircle(Vector2.Zero, radius, PlateColor);

        var terminator = radius * (1f - 2f * phase);
        var faceAlpha = Mathf.Min(1f, 0.84f * breathe * (1f + 0.10f * _holdGlow + 0.18f * _peak));
        var softShift = radius * 0.065f;

        // 三道错位的月面多边形把终止线做出柔和过渡；朔月/满月两端退化成零面积，单独跳过。
        DrawLitPass(terminator, radius, 1f, faceAlpha, _litCore);
        DrawLitPass(terminator - softShift, radius, 0.34f, faceAlpha, _litSoft);
        DrawLitPass(terminator - softShift * 2.2f, radius, 0.16f, faceAlpha, _litFaint);

        DrawSeams(radius);

        DrawArc(Vector2.Zero, radius, 0f, Mathf.Tau, 64, new Color(CrimsonColor, 0.42f), 1.15f, true);
        DrawArc(Vector2.Zero, radius + 1.4f, 0f, Mathf.Tau, 64, new Color(CrimsonColor, 0.20f), 0.9f, true);
        DrawArc(Vector2.Zero, radius - 0.5f, Mathf.Pi * 0.5f, Mathf.Pi * 1.5f, 28,
            new Color(FaceColor, 0.55f * faceAlpha), 1.35f, true);

        if (phase > 0.9f)
        {
            DrawArc(Vector2.Zero, radius, 0f, Mathf.Tau, 64,
                new Color(ContactColor, 0.45f * Mathf.Clamp((phase - 0.9f) * 10f, 0f, 1f)), 1.1f, true);
        }

        if (_rimFlash > 0.01f)
        {
            DrawArc(Vector2.Zero, radius + 2.2f, 0f, Mathf.Tau, 64,
                new Color(TriggerColor, 0.42f * _rimFlash), 1.6f, true);
        }
    }

    private void DrawLitPass(float terminator, float radius, float alphaScale, float faceAlpha, Vector2[] buffer)
    {
        // 终止线越接近两端的自圆，多边形面积越接近 0，比例低于此处即视为不可见。
        var clamped = Mathf.Clamp(terminator, -radius * 0.998f, radius);
        var litFraction = (radius - clamped) * 0.5f / radius;
        if (litFraction <= 0.012f)
            return;

        BuildLitPolygon(clamped, radius, buffer);
        DrawColoredPolygon(buffer, new Color(FaceColor, faceAlpha * alphaScale));
    }

    private void DrawSeams(float radius)
    {
        var origin = new Vector2(-0.14f * radius, 0.10f * radius);
        var ignite = (0.24f + 0.40f * Mathf.Max(_peak, _holdGlow * 0.7f) + 0.16f * _contact) *
                     (0.22f + 0.78f * Mathf.Clamp(_phase, 0f, 1f));

        foreach (var angle in SeamAngles)
        {
            var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var projection = origin.Dot(direction);
            var discriminant = projection * projection - origin.LengthSquared() + radius * radius;
            if (discriminant <= 0f)
                continue;

            var reach = -projection + Mathf.Sqrt(discriminant);
            if (reach <= 0f)
                continue;

            var perpendicular = new Vector2(-direction.Y, direction.X) * (radius * 0.055f);
            for (var i = 0; i < _seamPoints.Length; i++)
            {
                var t = i / (float)(_seamPoints.Length - 1);
                var end = 0.94f + 0.05f * Mathf.Abs(Mathf.Cos(angle));
            _seamPoints[i] = origin + direction * (reach * Mathf.Lerp(0.14f, end, t)) +
                                 perpendicular * (t * t);
            }

            var alpha = Mathf.Min(1f, ignite * (0.72f - 0.26f * Mathf.Cos(angle - 0.6f)));
            DrawPolyline(_seamPoints, new Color(CrimsonColor, alpha), 0.95f, true);
        }

    }

    private void DrawContactLine(float radius)
    {
        var direction = _swallowStart.LengthSquared() > 1f ? _swallowStart.Normalized() : new Vector2(0f, -1f);
        var angle = Mathf.Atan2(direction.Y, direction.X);
        var alpha = Mathf.Clamp(_contact, 0f, 1f);

        DrawArc(Vector2.Zero, radius * 0.93f, angle - 0.42f, angle + 0.42f, 16,
            new Color(FaceColor, 0.75f * alpha), 1.8f, true);
        DrawCircle(direction * (radius * 0.93f), 2.4f * alpha, new Color(ContactColor, 0.8f * alpha));
    }

    private void DrawFloorGlow(float radius)
    {
        if (_floorGlow <= 0.01f)
            return;

        DrawSetTransform(new Vector2(0f, _groundOffset), 0f, new Vector2(1f, 0.26f));
        DrawCircle(Vector2.Zero, radius * 1.7f, new Color(FaceColor, 0.13f * _floorGlow));
        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
    }

    private void DrawRimBurst(float radius)
    {
        for (var i = 0; i < 3; i++)
        {
            var progress = Mathf.Clamp((_rimBurst - i * 0.08f) / 0.72f, 0f, 1f);
            if (progress <= 0f || progress >= 1f)
                continue;

            var ringRadius = radius * (1.03f + i * 0.075f) + radius * 0.13f * EaseOutCubic(progress);
            var alpha = (1f - progress) * (1f - progress) * 0.42f;
            DrawArc(Vector2.Zero, ringRadius, 0f, Mathf.Tau, 56,
                new Color(i == 0 ? FaceColor : TriggerColor, alpha), 0.9f, true);
        }
    }

    /// <summary>终止线是一段椭圆：半轴 <c>a = R(1-2p)</c>，据此多边形面积恰好等于照亮比例。</summary>
    private void BuildLitPolygon(float terminator, float radius, Vector2[] buffer)
    {
        for (var i = 0; i <= LitSamples; i++)
        {
            var t = i / (float)LitSamples;
            var y = Mathf.Lerp(radius, -radius, t);
            buffer[i] = new Vector2(-Mathf.Sqrt(Mathf.Max(0f, radius * radius - y * y)), y);
        }

        for (var i = 0; i <= LitSamples; i++)
        {
            var t = i / (float)LitSamples;
            var y = Mathf.Lerp(-radius, radius, t);
            var x = terminator * Mathf.Sqrt(Mathf.Max(0f, 1f - y * y / (radius * radius)));
            buffer[LitSamples + 1 + i] = new Vector2(-x, y);
        }
    }

    private static Vector2 Bezier(Vector2 from, Vector2 control, Vector2 to, float t)
    {
        var inverse = 1f - t;
        return inverse * inverse * from + 2f * inverse * t * control + t * t * to;
    }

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
