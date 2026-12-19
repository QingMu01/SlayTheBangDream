using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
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

    private ColorRect _packet = null!;
    private SoundWaveRibbon _ribbon = null!;
    private SoundWaveChord _chord = null!;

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
    private Vector2 _targetSize = new(320f, 204f);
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

    public static float TravelSeconds => SoundWaveChord.Wait(HitWaitFast, HitWaitStandard);

    public static float AttackAnimWait(float attackAnimDelay) => SoundWaveChord.AttackAnimWait(attackAnimDelay);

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
        var chordPoint = casterPoint + SoundWaveChord.AnchorOffset;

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

    internal void FitTarget(Vector2 size) => _targetSize = size;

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
        _ribbon = new SoundWaveRibbon(GetNode<Node2D>("Ribbon"));
        _chord = new SoundWaveChord(GetNode<ColorRect>("Chord"));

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
        var rank = Math.Min(_index, 3);
        _ribbon.Configure([(_travel, _targetSize)], rank + 1);
        var count = 1 << rank;
        _gap = Mathf.Clamp(0.58f * _travel.Length() / Math.Max(count - 1, 1), 15f, 44f);
        var halfWidth = 100f + _gap * (count - 1);
        var size = new Vector2(2f * halfWidth, 304f);
        _packet.Size = size;
        _packet.PivotOffset = size * 0.5f;
        _packet.Rotation = _travel.Angle();
        _packet.SetInstanceShaderParameter("quad_size", size);
        _packet.SetInstanceShaderParameter("front_count", (float)count);

        _chord.Place(ToLocal(_chordPoint), Math.Min(_index, 7) + 1);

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
        _chord.Apply(time - _charge, charge, _relay ? 0.44f : 1f);
        _ribbon.Apply(flight, tail);
        ApplyPacket(charge, flight, tail);
    }

    private void ApplyPacket(float charge, float flight, float tail)
    {
        var spread = 1f - Mathf.Pow(1f - flight, 3f);
        var gap = Mathf.Lerp(Mathf.Min(_gap, 13f), _gap, spread);
        // 波前在落点前收窄，给小体型目标的意图和血条留空。
        var fit = Mathf.Clamp(_targetSize.Y * 0.40f, 39f, 94f);
        var height = Mathf.Lerp(24f + 20f * charge + 36f * spread, fit, Mathf.SmoothStep(0.52f, 1f, flight));
        var pull = _relay ? -38f * (1f - charge) : 0f;
        var advance = _travel * flight + _travel.Normalized() * (pull + 42f * tail);
        var gather = _relay ? charge : Mathf.SmoothStep(0.76f, 1f, charge);
        var fade = 1f - Mathf.SmoothStep(0f, 0.20f, tail);
        _packet.Position = advance - _packet.PivotOffset;
        _packet.SetInstanceShaderParameter("front_gap", gap);
        _packet.SetInstanceShaderParameter("half_height", height);
        _packet.SetInstanceShaderParameter("bow", Mathf.Lerp(7f, 0.34f * height, spread));
        _packet.SetInstanceShaderParameter("thickness", Mathf.Clamp(gap * 0.25f, 3.6f, 9f));
        _packet.SetInstanceShaderParameter("intensity", (0.58f + 0.42f * spread) * gather * fade);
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
