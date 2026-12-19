using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.TestSupport;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>激荡击弦与接力传播。翻倍和结算时序见 docs/mechanic-authoring.md 12.4。</summary>
[Tool]
public partial class SurgeWaveVfx : Node2D
{
    private const string ScenePath = "res://BangDreamInSpire/scenes/vfx/surge_wave_vfx.tscn";

    // 与卡牌 WithWaitBeforeHit 共用，蓄势另计角色攻击动画等待。
    public const float HitWaitFast = 0.08f;
    public const float HitWaitStandard = 0.12f;
    internal static readonly Vector2 ChordAnchorOffset = new(114f, -36f);

    private ColorRect _packet = null!;
    private ColorRect _chord = null!;
    private Polygon2D _core = null!;
    private Vector2 _coreBaseScale;
    private Color _coreBaseColor;

    private Vector2 _origin;
    private Vector2 _target;
    private Vector2 _chordPoint;
    private int _index;
    private bool _relay;
    private bool _isFinal;
    private float _charge;
    private float _flight;
    private bool _configured;
    private bool _previewRestart;
    private float _halfHeight = 102f;
    private Vector2 _travel;
    private float _gap;
    private Tween? _tween;

    private float TailSeconds => _isFinal ? 0.21f : 0.13f;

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

    [Export]
    public bool PreviewRestart
    {
        get => _previewRestart;
        set
        {
            _previewRestart = value;
            if (VfxPreviewSupport.IsPreviewRun(this))
                Replay();
        }
    }

    [Export(PropertyHint.Range, "0,3,1")]
    public int PreviewIndex
    {
        get => _index;
        set
        {
            _index = Mathf.Clamp(value, 0, 3);
            if (VfxPreviewSupport.IsPreviewRun(this))
                Replay();
        }
    }

    public static float TravelSeconds =>
        IsInstantMode ? 0.05f : IsFastMode ? HitWaitFast : HitWaitStandard;

    private static FastModeType? CurrentFastMode
    {
        get
        {
            // 单独预览 / 编辑器里没有存档管理器，按普通模式取时长。
            var saveManager = SaveManager.Instance;
            return saveManager?.PrefsSave?.FastMode;
        }
    }

    private static bool IsFastMode => CurrentFastMode == FastModeType.Fast;

    private static bool IsInstantMode => CurrentFastMode == FastModeType.Instant;

    /// <summary>蓄势时长需与 <c>CreatureCmd.TriggerAnim</c> 的快速模式缩放一致。</summary>
    public static float AttackAnimWait(float attackAnimDelay) => IsInstantMode
        ? 0.05f
        : IsFastMode
            ? Mathf.Min(attackAnimDelay * 0.5f, 0.25f)
            : attackAnimDelay;

    public static SurgeWaveVfx? Create(
        Creature caster, Creature? previousTarget, Creature target, int index, int totalHits, float attackAnimDelay)
    {
        if (TestMode.IsOn)
            return null;

        var room = NCombatRoom.Instance;
        if (room?.GetCreatureNode(caster) is not { } casterNode ||
            room.GetCreatureNode(target) is not { } targetNode)
            return null;

        var casterPoint = casterNode.VfxSpawnPosition;
        var targetPoint = targetNode.VfxSpawnPosition;
        var chordPoint = casterPoint + ChordAnchorOffset;

        var previousNode = index > 0 && previousTarget != null ? room.GetCreatureNode(previousTarget) : null;
        var origin = previousNode == null
            ? chordPoint
            : RelayOrigin(previousNode.VfxSpawnPosition, targetPoint, previousNode.Hitbox.Size.X);

        var vfx = BangDreamPreloadManager.GetScene(ScenePath).Instantiate<SurgeWaveVfx>();
        vfx.FitTarget(targetNode.Hitbox.Size);
        vfx.Configure(origin, targetPoint, chordPoint, index, totalHits, previousNode != null,
            AttackAnimWait(attackAnimDelay), TravelSeconds);
        return vfx;
    }

    internal static Vector2 RelayOrigin(Vector2 previous, Vector2 target, float width)
    {
        // 相邻大体型的命中框可能重叠，声源越过目标会让波朝反方向飞。
        var delta = target - previous;
        return previous + delta.Normalized() * Mathf.Min(width * 0.30f, delta.Length() * 0.5f);
    }

    internal void FitTarget(Vector2 size)
    {
        // 矮小目标的意图和血条紧邻身体，收波时要让出两端。
        _halfHeight = size.Y > 0f ? Mathf.Clamp(size.Y * 0.50f, 68f, 120f) : 102f;
    }

    public void Configure(
        Vector2 origin, Vector2 target, Vector2 chordPoint, int index, int totalHits, bool relay,
        float charge, float flight)
    {
        _origin = origin;
        _target = target;
        _chordPoint = chordPoint;
        _index = Mathf.Max(0, index);
        _relay = relay;
        _isFinal = _index >= Mathf.Max(totalHits - 1, 0);
        _charge = Mathf.Max(0f, charge);
        _flight = Mathf.Max(0.02f, flight);
        _configured = true;
        if (IsNodeReady())
            Replay();
    }

    public override void _Ready()
    {
        _packet = GetNode<ColorRect>("Packet");
        _chord = GetNode<ColorRect>("Chord");
        _core = GetNode<Polygon2D>("Chord/Core");
        _coreBaseScale = _core.Scale;
        _coreBaseColor = _core.Color;

        if (VfxPreviewSupport.AutoPlayOnReady)
            Replay();
    }

    public void Replay()
    {
        _tween?.Kill();
        if (!_configured)
            SetUpPreview();

        GlobalPosition = _origin;
        // 缩放特效或后景图层时，世界落点仍须对齐敌人。
        _travel = ToLocal(_target);
        var count = 1 << Math.Min(_index, 3);
        _gap = Mathf.Clamp(0.52f * _travel.Length() / Math.Max(count - 1, 1), 13f, 34f);
        // 速度线比单弧更长，八道波前的最后一弧则可能超过速度线。
        var halfWidth = Mathf.Max(232f, 112f + _gap * (count - 1));
        var size = new Vector2(2f * halfWidth, 304f);
        _packet.Size = size;
        _packet.PivotOffset = size * 0.5f;
        _packet.Rotation = _travel.Angle();
        _packet.SetInstanceShaderParameter("quad_size", size);
        _packet.SetInstanceShaderParameter("front_count", (float)count);

        var strings = Math.Min(_index, 7) + 1;
        _chord.Position = ToLocal(_chordPoint) - _chord.PivotOffset + Vector2.Right * (strings - 1) * 6f;
        _chord.SetInstanceShaderParameter("front_count", (float)strings);
        _chord.SetInstanceShaderParameter("front_gap", 12f);

        ApplyState(0f);
        var duration = _charge + _flight + TailSeconds;
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(ApplyState), 0f, duration, duration);
        _tween.Finished += OnPlaybackFinished;
    }

    private void SetUpPreview()
    {
        VfxPreviewSupport.CenterForPreview(this);
        _chordPoint = GlobalPosition + new Vector2(-620f, 30f);
        _relay = _index > 0 && !PreviewRestart;
        _origin = _relay ? _chordPoint + new Vector2(540f, 10f) : _chordPoint;
        _target = _chordPoint + new Vector2(900f, -40f);
        _charge = AttackAnimWait(0.15f);
        _flight = TravelSeconds;
        _isFinal = _index >= 3;
    }

    private void ApplyState(float time)
    {
        var charge = Mathf.Clamp(time / Mathf.Max(_charge, 0.001f), 0f, 1f);
        var flight = Mathf.Clamp((time - _charge) / _flight, 0f, 1f);
        var tail = Mathf.Clamp((time - _charge - _flight) / TailSeconds, 0f, 1f);
        ApplyChord(time - _charge, charge);
        ApplyPacket(charge, flight, tail);
    }

    private void ApplyChord(float sinceLaunch, float charge)
    {
        var release = Mathf.Clamp(sinceLaunch / 0.09f, 0f, 1f);
        var pull = Mathf.Sin(charge * Mathf.Pi * 0.5f);
        var recoil = Mathf.Sin(release * Mathf.Tau) * (1f - release);
        var strength = _relay ? 0.44f : 1f;
        var bow = -16f * pull * (1f - release) + 24f * recoil;
        _chord.SetInstanceShaderParameter("bow", bow);
        _chord.SetInstanceShaderParameter("intensity", strength * (1f - release) * (0.25f + 0.75f * pull));
        _chord.SetInstanceShaderParameter("half_height", Mathf.Lerp(38f, 82f, pull));
        var snap = Mathf.Clamp(1f - Mathf.Abs(sinceLaunch) / 0.066f, 0f, 1f);
        _core.Scale = _coreBaseScale * (0.45f + snap * 0.75f);
        _core.Color = _coreBaseColor with { A = _coreBaseColor.A * strength * snap };
    }

    private void ApplyPacket(float charge, float flight, float tail)
    {
        var spread = 1f - Mathf.Pow(1f - flight, 3f);
        var gap = Mathf.Lerp(Mathf.Min(_gap, 14f), _gap, spread);
        var close = Mathf.SmoothStep(0.48f, 1f, flight);
        var height = Mathf.Lerp(32f + 31f * charge + (_relay ? 27f : 48f) * spread, _halfHeight, close);
        var thickness = gap * Mathf.Lerp(_relay ? 0.33f : 0.51f, 0.60f, close);
        var bow = Mathf.Lerp(12f + 44f * spread, _halfHeight * 0.40f, close);
        var pull = _relay ? -42f * (1f - charge) : 0f;
        var reach = (_isFinal ? 164f : 64f) * tail;
        var advance = _travel * flight + _travel.Normalized() * (pull + reach);
        _packet.Position = advance - _packet.PivotOffset;
        _packet.SetInstanceShaderParameter("front_gap", gap);
        _packet.SetInstanceShaderParameter("half_height", height * (1f - 0.24f * tail));
        _packet.SetInstanceShaderParameter("bow", bow + 16f * tail);
        // 尾迹长约 170px，离弦前显示会划过演奏者的脸。
        var streaks = Mathf.Sin(Mathf.Pi * flight) * Mathf.SmoothStep(170f, 310f, advance.Length());
        _packet.SetInstanceShaderParameter("speed_lines", streaks);
        _packet.SetInstanceShaderParameter("thickness", thickness * (0.30f + 0.70f * charge) * (1f - 0.7f * tail));
        _packet.SetInstanceShaderParameter("split", Mathf.SmoothStep(0.04f, 0.83f, tail));
        var gather = _relay ? charge : Mathf.SmoothStep(0.60f, 1f, charge);
        _packet.SetInstanceShaderParameter("intensity", gather * (1f - tail));
    }

    private void OnPlaybackFinished()
    {
        if (VfxPreviewSupport.ShouldSelfFree(this))
        {
            this.QueueFreeSafely();
            return;
        }

        if (LoopPreview)
        {
            _index = (_index + 1) % 4;
            Replay();
        }
    }
}
