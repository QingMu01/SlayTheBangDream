using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Random;
using Environment = Godot.Environment;
using Timer = Godot.Timer;

namespace BangDreamInSpire.Scripts.Nodes.VFX;

/// <summary>余音资源量轨道饰件（HDR SubViewport 双层）。</summary>
[Tool]
public sealed partial class NLingeredOrbitVfx : Node2D
{
    public const string AttachmentId = "lingered_orbit_vfx";
    public const string AttachmentName = "LingeredOrbitVfx";

    /// <summary>
    /// 环绕件的统一冷白：余音是「被团住的声音」，与飞回来的蓝色回波球是同一种东西，
    /// 四色随机既与资源语义无关、也对不上回波球。描边用祥子蓝压住轮廓。
    /// </summary>
    private static readonly Color NoteGlowColor = new(0.918f, 0.949f, 1.0f, 0.9f);

    /// <summary>图集里最简单的三格（八分 / 四分音符）：实战尺寸下只有这几个字形读得出。</summary>
    private static readonly int[] SimpleNoteFrames = [6, 7, 8];

    /// <summary>玻璃球的局部画布边长：音符节点缩放 0.36，对应屏幕直径约 60px（球体占画布 0.8）。</summary>
    private const float OrbSize = 167f;

    private const float OrbitAngularSpeed = 0.72f;
    private const float LayoutFollowSpeed = 8f;
    /// <summary>音符节点缩放：图集单格 85px，字形核心约 68px 高，缩到字高 24px 才不会把球塞满。</summary>
    private const float NoteBaseScale = 0.36f;
    private const float GatherDuration = 0.34f;
    private const float ExplosionDuration = 0.28f;
    private const float ExplosionHoldDuration = 0.045f;
    private const float NoteFadeInDuration = 0.1f;
    private const float ExplosionFadeOutDuration = 0.2f;
    private const float PreviewRiseSpeed = 10f;
    private const float PreviewReturnSpeed = 16f;
    private const float PreviewCleanupDelay = 0.75f;

    private readonly List<OrbitNote> _notes = [];
    private readonly Queue<ResourceVisualChange> _pendingChanges = [];
    private readonly List<OrbitNote> _previewNotes = [];

    private NCreature? _creature;
    private Node2D? _backRenderLayer;
    private Node2D? _frontRenderLayer;
    private Node2D? _effectRenderLayer;
    private Node2D? _backDisplayLayer;
    private Node2D? _frontDisplayLayer;
    private SubViewport? _backViewport;
    private SubViewport? _frontViewport;
    private Sprite2D? _noteTemplate;
    private Sprite2D? _particleTemplate;
    private ColorRect? _orbTemplate;
    private GatherBatch? _gatherBatch;
    private ExplosionBatch? _explosionBatch;
    private ResourceVisualChange? _activeChange;
    private int? _pendingInitialAmount;
    private int _previewRevision;
    private float _previewCleanupRemaining = -1f;
    private float _orbitPhase;
    private Vector2 _orbitRadius = new(112f, 38f);
    private float _previewHeight = 138f;
    private bool _initialized;
    private bool _isExiting;
    private Timer? _previewDemoTimer;
    private int _previewDemoAmount = 3;

    /// <summary>预览时展示的音符数量。</summary>
    [Export(PropertyHint.Range, "0,12,1")]
    public int PreviewAmount { get; set; } = 3;

    /// <summary>预览时周期性触发一次增减演示（展示聚集/爆散动画）。游戏内无效。</summary>
    [Export] public bool LoopPreview { get; set; } = true;

    /// <summary>勾选即重播一次预览（自动复位，便于反复触发）。</summary>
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

    public static NLingeredOrbitVfx Create(NCreature creature)
    {
        var vfx = PreloadKey.LingeredOrbitVfx.GetScene().Instantiate<NLingeredOrbitVfx>();
        vfx._creature = creature;
        return vfx;
    }

    /// <summary>
    /// 单独预览入口：无 Creature 时按缺省轨道参数初始化，并驱动一次展示。
    /// 游戏内由 LingeredOrbitManager 通过 Initialize/SubmitResourceAmount 驱动，不经过此处。
    /// </summary>
    public void BeginPreview()
    {
        if (!IsNodeReady())
            return;

        // 预览时摆到视口中心。游戏内由绑定生物的位置决定，不进入此分支。
        VfxPreviewSupport.CenterForPreview(this);

        Initialize(PreviewAmount);
        _previewDemoAmount = PreviewAmount;

        if (!LoopPreview)
        {
            StopPreviewDemo();
            return;
        }

        if (_previewDemoTimer != null)
            return;

        // 独立 Timer 驱动增减演示，与逐帧动画循环解耦。
        _previewDemoTimer = new Timer { WaitTime = 2.5f, Autostart = true };
        _previewDemoTimer.Timeout += OnPreviewDemoTick;
        AddChild(_previewDemoTimer);
    }

    private void StopPreviewDemo()
    {
        if (_previewDemoTimer == null)
            return;

        _previewDemoTimer.Timeout -= OnPreviewDemoTick;
        _previewDemoTimer.QueueFree();
        _previewDemoTimer = null;
    }

    private void OnPreviewDemoTick()
    {
        // 在 1 与 PreviewAmount 之间来回变化，展示聚集与爆散两种动画。
        _previewDemoAmount = _previewDemoAmount > 1 ? 1 : PreviewAmount;
        SubmitResourceAmount(_previewDemoAmount, _previewDemoAmount);
    }

    public override void _Ready()
    {
        _backRenderLayer = GetNode<Node2D>("%Back");
        _frontRenderLayer = GetNode<Node2D>("%Front");
        _effectRenderLayer = GetNode<Node2D>("%Effects");
        _backDisplayLayer = GetNode<Node2D>("%BackDisplay");
        _frontDisplayLayer = GetNode<Node2D>("%FrontDisplay");
        _backViewport = GetNode<SubViewport>("%BackViewport");
        _frontViewport = GetNode<SubViewport>("%FrontViewport");
        _noteTemplate = GetNode<Sprite2D>("%NoteTemplate");
        _particleTemplate = GetNode<Sprite2D>("%ParticleTemplate");
        _orbTemplate = GetNodeOrNull<ColorRect>("%OrbTemplate");
        _noteTemplate.Visible = false;

        ConfigureHdrViewport(_backViewport);
        ConfigureHdrViewport(_frontViewport);
        SetRenderActive(false);

        if (_creature != null)
        {
            UpdateCreatureBoundsMetrics();
            AttachDisplayLayersToCreature();
        }

        SetProcess(false);
        if (_pendingInitialAmount is { } initialAmount)
        {
            Initialize(initialAmount);
        }

        // 仅在「F6 单独运行预览」时自行驱动一次展示；游戏内由管理器驱动，不进入此分支。
        if (VfxPreviewSupport.IsPreviewRun(this))
            CallDeferred(nameof(BeginPreview));
    }

    public override void _ExitTree()
    {
        _isExiting = true;
        StopPreviewDemo();
        _pendingChanges.Clear();
        _previewNotes.Clear();
        _activeChange = null;
        _gatherBatch = null;
        _explosionBatch = null;
        QueueFreeDetachedLayer(_backDisplayLayer);
        QueueFreeDetachedLayer(_frontDisplayLayer);
        _backRenderLayer = null;
        _frontRenderLayer = null;
        _effectRenderLayer = null;
        _backDisplayLayer = null;
        _frontDisplayLayer = null;
        _backViewport = null;
        _frontViewport = null;
    }

    public override void _Process(double delta)
    {
        if (!_initialized || _isExiting ||
            _backRenderLayer == null || _frontRenderLayer == null || _effectRenderLayer == null ||
            _backDisplayLayer == null || _frontDisplayLayer == null)
        {
            return;
        }

        var frameDelta = (float)delta;
        SyncDisplayLayersToCreature();
        _orbitPhase = Mathf.PosMod(_orbitPhase + OrbitAngularSpeed * frameDelta, Mathf.Tau);

        UpdatePreviewCleanup(frameDelta);
        UpdateNotes(frameDelta);

        if (_gatherBatch != null)
        {
            UpdateGatherBatch(frameDelta);
        }
        else if (_explosionBatch != null)
        {
            UpdateExplosionBatch(frameDelta);
        }
        else
        {
            StartNextResourceChange();
        }
    }

    public void Initialize(int initialAmount)
    {
        if (!IsNodeReady())
        {
            _pendingInitialAmount = initialAmount;
            return;
        }

        _pendingInitialAmount = null;
        _isExiting = false;
        _initialized = true;
        _previewRevision = 0;
        _previewCleanupRemaining = -1f;
        _pendingChanges.Clear();
        _activeChange = null;
        _gatherBatch = null;
        _explosionBatch = null;
        SetRenderActive(true);
        UpdateCreatureBoundsMetrics();
        SyncDisplayLayersToCreature();
        ClearEffectLayer();
        SetAmountImmediately(Math.Max(0, initialAmount));
        SetProcess(true);
    }

    public void Shutdown()
    {
        _initialized = false;
        SetProcess(false);
        _pendingChanges.Clear();
        _activeChange = null;
        _gatherBatch = null;
        _explosionBatch = null;
        _previewNotes.Clear();
        _previewCleanupRemaining = -1f;
        ClearAllNotes();
        ClearEffectLayer();
        SetRenderActive(false);
    }

    public void SubmitResourceAmount(int targetAmount, int previewAmountAfter)
    {
        if (!_initialized)
        {
            return;
        }

        var change = new ResourceVisualChange(
            Math.Max(0, targetAmount),
            Math.Max(0, previewAmountAfter),
            _previewRevision);

        // 队列语义：每次资源量变化排队播一段聚集/爆散动画（见 _Process 的 StartNextResourceChange）。
        // 同一目标值的待处理变更只保留最新一条，避免连续提交同一目标时重复排队、显示滞后；
        // 新变更始终排在队尾，因此最终的视觉数量仍等于最后一次提交的目标值。
        if (_pendingChanges.Any(pending => pending.TargetAmount == change.TargetAmount))
        {
            var retained = _pendingChanges
                .Where(pending => pending.TargetAmount != change.TargetAmount)
                .ToArray();
            _pendingChanges.Clear();
            foreach (var pending in retained)
            {
                _pendingChanges.Enqueue(pending);
            }
        }

        _pendingChanges.Enqueue(change);
    }

    public void ShowPreview(int amount)
    {
        _previewRevision++;
        _previewCleanupRemaining = -1f;
        ApplyPreviewAmount(Math.Max(0, amount));
    }

    public void CancelPreview()
    {
        _previewRevision++;
        ClearPreview();
    }

    public void SchedulePreviewCleanup()
    {
        if (_previewNotes.Count > 0)
        {
            _previewCleanupRemaining = PreviewCleanupDelay;
        }
    }

    private void StartNextResourceChange()
    {
        if (_pendingChanges.Count == 0)
        {
            return;
        }

        _activeChange = _pendingChanges.Dequeue();
        if (_activeChange.TargetAmount > _notes.Count)
        {
            StartGather(_activeChange.TargetAmount - _notes.Count);
            return;
        }

        if (_activeChange.TargetAmount < _notes.Count)
        {
            StartExplosion(_notes.Count - _activeChange.TargetAmount);
            return;
        }

        CompleteActiveResourceChange();
    }

    private void StartGather(int amount)
    {
        if (_effectRenderLayer == null)
        {
            SetAmountImmediately(_activeChange!.TargetAmount);
            CompleteActiveResourceChange();
            return;
        }

        var newNotes = new List<OrbitNote>(amount);
        for (var i = 0; i < amount; i++)
        {
            var note = CreateNote(visible: false);
            _notes.Add(note);
            newNotes.Add(note);
        }

        AssignEvenSlots();

        var particles = new List<GatherParticle>(amount * 6);
        foreach (var note in newNotes)
        {
            var predictedAngle = _orbitPhase + note.TargetSlotOffset + OrbitAngularSpeed * GatherDuration;
            var endpoint = GetOrbitPosition(predictedAngle);
            for (var particleIndex = 0; particleIndex < 6; particleIndex++)
            {
                var sourceAngle = Rng.Chaotic.NextFloat(0f, Mathf.Tau);
                var sourceRadius = Rng.Chaotic.NextFloat(58f, 125f);
                var start = new Vector2(
                    Mathf.Cos(sourceAngle) * sourceRadius,
                    Mathf.Sin(sourceAngle) * sourceRadius * 0.62f);
                var direction = (endpoint - start).Normalized();
                var perpendicular = new Vector2(-direction.Y, direction.X);
                var control = (start + endpoint) * 0.5f +
                              perpendicular * Rng.Chaotic.NextFloat(-48f, 48f);
                var particleScale = Rng.Chaotic.NextFloat(0.012f, 0.032f);
                var sprite = CreateParticleSprite(particleScale);
                sprite.Position = start;
                _effectRenderLayer.AddChild(sprite);
                particles.Add(new GatherParticle(
                    sprite,
                    note,
                    start,
                    control,
                    particleScale,
                    Rng.Chaotic.NextFloat(0f, 0.055f)));
            }
        }

        _gatherBatch = new GatherBatch(newNotes, particles);
    }

    private void UpdateGatherBatch(float delta)
    {
        var batch = _gatherBatch!;
        batch.Elapsed += delta;

        foreach (var particle in batch.Particles)
        {
            var progress = Mathf.Clamp(
                (batch.Elapsed - particle.Delay) / (GatherDuration - particle.Delay),
                0f,
                1f);
            var easedProgress = SmoothStep(progress);
            var remaining = Mathf.Max(0f, GatherDuration - batch.Elapsed);
            var predictedEnd = GetOrbitPosition(
                _orbitPhase +
                particle.TargetNote.TargetSlotOffset +
                OrbitAngularSpeed * remaining);
            particle.Sprite.Position = QuadraticBezier(
                particle.Start,
                particle.Control,
                predictedEnd,
                easedProgress);
            particle.Sprite.Modulate = new Color(1f, 1f, 1f, Mathf.Lerp(0.9f, 0.2f, progress));
            particle.Sprite.Scale = Vector2.One *
                                    Mathf.Lerp(particle.StartScale, particle.StartScale * 0.3f, easedProgress);
        }

        if (batch.Elapsed < GatherDuration)
        {
            return;
        }

        foreach (var particle in batch.Particles)
        {
            particle.Sprite.QueueFree();
        }

        foreach (var note in batch.NewNotes)
        {
            note.Sprite.Visible = true;
            note.Sprite.Modulate = new Color(
                note.Sprite.Modulate.R,
                note.Sprite.Modulate.G,
                note.Sprite.Modulate.B,
                0f);
            note.PopElapsed = 0f;
            note.FadeInElapsed = 0f;
        }

        _gatherBatch = null;
        CompleteActiveResourceChange();
    }

    private void StartExplosion(int amount)
    {
        if (_effectRenderLayer == null)
        {
            SetAmountImmediately(_activeChange!.TargetAmount);
            CompleteActiveResourceChange();
            return;
        }

        var selected = SelectNotesForRemoval(amount);
        var bursts = new List<ExplosionBurst>(selected.Count);
        foreach (var note in selected)
        {
            var position = note.Sprite.Position;
            var burstSprite = CreateNoteSprite(note.GlowColor);
            burstSprite.Frame = note.Sprite.Frame;
            burstSprite.Position = position;
            burstSprite.Scale = note.Sprite.Scale;
            var burstModulate = note.Sprite.Modulate;
            burstModulate.A = Math.Max(0.85f, burstModulate.A);
            burstSprite.Modulate = burstModulate;
            _effectRenderLayer.AddChild(burstSprite);

            const float flashStartScale = 0.035f;
            var flash = CreateParticleSprite(flashStartScale);
            flash.Position = position;
            flash.Modulate = new Color(0.72f, 0.9f, 1f, 0.9f);
            _effectRenderLayer.AddChild(flash);

            var particles = new List<ExplosionParticle>(10);
            for (var particleIndex = 0; particleIndex < 10; particleIndex++)
            {
                var angle = Mathf.Tau * particleIndex / 10f + Rng.Chaotic.NextFloat(-0.16f, 0.16f);
                var direction = Vector2.FromAngle(angle);
                var particleScale = Rng.Chaotic.NextFloat(0.018f, 0.042f);
                var particle = CreateParticleSprite(particleScale);
                particle.Position = position;
                particle.Modulate = new Color(0.78f, 0.92f, 1f);
                _effectRenderLayer.AddChild(particle);
                particles.Add(new ExplosionParticle(
                    particle,
                    position,
                    direction * Rng.Chaotic.NextFloat(135f, 225f),
                    particleScale));
            }

            bursts.Add(new ExplosionBurst(
                burstSprite,
                flash,
                burstSprite.Scale,
                burstSprite.Modulate,
                particles));
            _notes.Remove(note);
            _previewNotes.Remove(note);
            note.Sprite.QueueFree();
        }

        AssignEvenSlots();
        _explosionBatch = new ExplosionBatch(bursts);
    }

    private void UpdateExplosionBatch(float delta)
    {
        var batch = _explosionBatch!;
        batch.Elapsed += delta;
        var progress = Mathf.Clamp(batch.Elapsed / ExplosionDuration, 0f, 1f);
        var easedProgress = EaseOutCubic(progress);
        var fadeProgress = SmoothStep(Mathf.Clamp(
            (batch.Elapsed - ExplosionHoldDuration) / ExplosionFadeOutDuration,
            0f,
            1f));
        var flashProgress = SmoothStep(Mathf.Clamp(batch.Elapsed / 0.1f, 0f, 1f));

        foreach (var burst in batch.Bursts)
        {
            burst.Note.Scale = burst.StartScale * Mathf.Lerp(1f, 1.38f, easedProgress);
            var brightness = Mathf.Lerp(1f, 1.3f, 1f - flashProgress);
            burst.Note.Modulate = new Color(
                Math.Min(1f, burst.StartModulate.R * brightness),
                Math.Min(1f, burst.StartModulate.G * brightness),
                Math.Min(1f, burst.StartModulate.B * brightness),
                burst.StartModulate.A * (1f - fadeProgress));
            burst.Flash.Scale = Vector2.One * Mathf.Lerp(0.035f, 0.11f, easedProgress);
            burst.Flash.Modulate = new Color(
                0.72f,
                0.9f,
                1f,
                0.9f * (1f - fadeProgress));
            foreach (var particle in burst.Particles)
            {
                particle.Sprite.Position = particle.Start + particle.Velocity *
                    (ExplosionDuration * easedProgress);
                particle.Sprite.Modulate = new Color(0.78f, 0.92f, 1f, 1f - fadeProgress);
                var particlePulse = Mathf.Sin(progress * Mathf.Pi);
                particle.Sprite.Scale = Vector2.One *
                                        (particle.StartScale * Mathf.Lerp(0.8f, 1.35f, particlePulse));
            }
        }

        if (batch.Elapsed < ExplosionDuration)
        {
            return;
        }

        foreach (var burst in batch.Bursts)
        {
            burst.Note.QueueFree();
            burst.Flash.QueueFree();
            foreach (var particle in burst.Particles)
            {
                particle.Sprite.QueueFree();
            }
        }

        _explosionBatch = null;
        CompleteActiveResourceChange();
    }

    private List<OrbitNote> SelectNotesForRemoval(int amount)
    {
        var selected = new List<OrbitNote>(amount);
        foreach (var previewNote in _previewNotes)
        {
            if (_notes.Contains(previewNote) && !selected.Contains(previewNote))
            {
                selected.Add(previewNote);
                if (selected.Count == amount)
                {
                    return selected;
                }
            }
        }

        for (var index = _notes.Count - 1; index >= 0 && selected.Count < amount; index--)
        {
            var note = _notes[index];
            if (!selected.Contains(note))
            {
                selected.Add(note);
            }
        }

        return selected;
    }

    private void CompleteActiveResourceChange()
    {
        var completedChange = _activeChange;
        if (completedChange == null)
        {
            return;
        }

        if (_notes.Count != completedChange.TargetAmount)
        {
            SetAmountImmediately(completedChange.TargetAmount);
        }

        _activeChange = null;
        if (completedChange.PreviewRevision == _previewRevision)
        {
            ApplyPreviewAmount(completedChange.PreviewAmountAfter);
        }
    }

    private void SetAmountImmediately(int amount)
    {
        ClearAllNotes();
        for (var i = 0; i < amount; i++)
        {
            _notes.Add(CreateNote(visible: true));
        }

        AssignEvenSlots(immediately: true);
    }

    private void ClearAllNotes()
    {
        foreach (var note in _notes)
        {
            if (IsInstanceValid(note.Sprite))
            {
                note.Sprite.QueueFree();
            }
        }

        _notes.Clear();
        _previewNotes.Clear();
    }

    private void ClearEffectLayer()
    {
        if (_effectRenderLayer == null)
        {
            return;
        }

        foreach (var child in _effectRenderLayer.GetChildren())
        {
            child.QueueFree();
        }
    }

    private OrbitNote CreateNote(bool visible)
    {
        var glowColor = NoteGlowColor;
        var sprite = CreateNoteSprite(glowColor);
        var motionBlurSprites = CreatePreviewMotionBlurSprites(sprite);
        // 球在运动模糊副本之后挂，否则副本会把球一起复制走。
        var orb = CreateOrb(sprite);
        sprite.Visible = visible;
        (_frontRenderLayer ?? this).AddChild(sprite);
        return new OrbitNote(sprite, motionBlurSprites, glowColor)
        {
            PreviewPhase = Rng.Chaotic.NextFloat(0f, Mathf.Tau),
            PopElapsed = visible ? -1f : 0f,
            FadeInElapsed = -1f,
            Orb = orb
        };
    }

    /// <summary>玻璃球：垫在白色字形之下，与飞回来的回波球是同一种视觉单元。</summary>
    private ColorRect? CreateOrb(Sprite2D note)
    {
        if (_orbTemplate == null)
            return null;

        var orb = (ColorRect)_orbTemplate.Duplicate();
        orb.Visible = true;
        orb.ShowBehindParent = true;
        orb.SetInstanceShaderParameter("quad_size", new Vector2(OrbSize, OrbSize));
        orb.SetInstanceShaderParameter("alpha", 1f);
        note.AddChild(orb);
        return orb;
    }

    private Sprite2D CreateNoteSprite(Color glowColor)
    {
        if (_noteTemplate == null)
        {
            throw new InvalidOperationException("Note template is not initialized.");
        }

        var sprite = (Sprite2D)_noteTemplate.Duplicate();
        sprite.Visible = true;
        sprite.Modulate = Colors.White;
        sprite.Frame = Rng.Chaotic.NextItem(SimpleNoteFrames);
        sprite.SetInstanceShaderParameter("outline_color", glowColor);
        return sprite;
    }

    private static Sprite2D[] CreatePreviewMotionBlurSprites(Sprite2D source)
    {
        var nearTrail = (Sprite2D)source.Duplicate();
        var farTrail = (Sprite2D)source.Duplicate();
        ConfigurePreviewMotionBlurSprite(nearTrail);
        ConfigurePreviewMotionBlurSprite(farTrail);
        source.AddChild(farTrail);
        source.AddChild(nearTrail);
        return [nearTrail, farTrail];
    }

    private static void ConfigurePreviewMotionBlurSprite(Sprite2D sprite)
    {
        sprite.Visible = false;
        sprite.ShowBehindParent = true;
    }

    private Sprite2D CreateParticleSprite(float scale)
    {
        if (_particleTemplate == null)
        {
            throw new InvalidOperationException("Particle template is not initialized.");
        }

        var sprite = (Sprite2D)_particleTemplate.Duplicate();
        sprite.Visible = true;
        sprite.Scale = Vector2.One * scale;
        return sprite;
    }

    private void AssignEvenSlots(bool immediately = false)
    {
        if (_notes.Count == 0)
        {
            return;
        }

        for (var index = 0; index < _notes.Count; index++)
        {
            var target = Mathf.Tau * index / _notes.Count;
            _notes[index].TargetSlotOffset = target;
            if (immediately || !_notes[index].Sprite.Visible)
            {
                _notes[index].CurrentSlotOffset = target;
            }
        }
    }

    private void UpdateNotes(float delta)
    {
        var time = Time.GetTicksMsec() * 0.001f;
        foreach (var note in _notes)
        {
            note.CurrentSlotOffset = Mathf.LerpAngle(
                note.CurrentSlotOffset,
                note.TargetSlotOffset,
                1f - Mathf.Exp(-LayoutFollowSpeed * delta));

            var orbitAngle = _orbitPhase + note.CurrentSlotOffset;
            var orbitPosition = GetOrbitPosition(orbitAngle);
            var depth = Mathf.Sin(orbitAngle);
            var isPreviewed = _previewNotes.Contains(note);
            note.PreviewBlend = Mathf.MoveToward(
                note.PreviewBlend,
                isPreviewed ? 1f : 0f,
                (isPreviewed ? PreviewRiseSpeed : PreviewReturnSpeed) * delta);

            var position = orbitPosition;
            if (note.PreviewBlend > 0f)
            {
                var previewIndex = _previewNotes.IndexOf(note);
                var centeredIndex = previewIndex - (_previewNotes.Count - 1) * 0.5f;
                var headPosition = new Vector2(
                    centeredIndex * 34f,
                    -_previewHeight + Mathf.Abs(centeredIndex) * 4f);
                var shake = new Vector2(
                    Mathf.Sin(Time.GetTicksMsec() * 0.009f + note.PreviewPhase) * 2.2f,
                    Mathf.Cos(Time.GetTicksMsec() * 0.011f + note.PreviewPhase) * 1.5f);
                position = orbitPosition.Lerp(headPosition + shake, SmoothStep(note.PreviewBlend));
            }

            note.Sprite.Position = position;

            var popScale = UpdatePopScale(note, delta);
            var depthScale = depth < 0f
                ? Mathf.Lerp(0.7f, 0.86f, depth + 1f)
                : Mathf.Lerp(0.9f, 1.04f, depth);
            var glowPulse = 1f + Mathf.Sin(time * 2.4f + note.VisualPhase) * 0.045f;
            var scale = note.PreviewBlend > 0f
                ? NoteBaseScale
                : NoteBaseScale * depthScale * popScale * glowPulse;
            note.Sprite.Scale = Vector2.One * scale;
            note.Sprite.Rotation =
                Mathf.Sin(time * 1.35f + note.VisualPhase) * 0.085f +
                Mathf.Cos(orbitAngle) * 0.035f;
            UpdatePreviewMotionBlur(note, position);

            var backBrightness = Mathf.Lerp(0.52f, 0.76f, depth + 1f);
            var brightness = depth < 0f ? backBrightness : 1f;
            brightness = Mathf.Lerp(brightness, 1f, note.PreviewBlend);
            var fadeInAlpha = UpdateFadeInAlpha(note, delta);
            note.Sprite.Modulate = new Color(
                brightness,
                brightness,
                brightness,
                fadeInAlpha);

            var depthGlow = depth < 0f
                ? Mathf.Lerp(0.42f, 0.72f, depth + 1f)
                : Mathf.Lerp(0.82f, 1.08f, depth);
            var glowIntensity = Mathf.Lerp(depthGlow, 1.15f, note.PreviewBlend) * glowPulse;
            var glowColor = note.GlowColor;
            glowColor.R *= glowIntensity;
            glowColor.G *= glowIntensity;
            glowColor.B *= glowIntensity;
            glowColor.A *= fadeInAlpha;
            note.Sprite.SetInstanceShaderParameter("outline_color", glowColor);

            // 玻璃球跟着音符一起淡入；呼吸相位逐球错开，相邻球不同步才不像一排贴图。
            if (note.Orb != null)
            {
                note.Orb.SetInstanceShaderParameter("alpha", fadeInAlpha);
                note.Orb.SetInstanceShaderParameter("phase", time * 0.35f + note.VisualPhase);
                // 身后的球压暗一档，与字形的纵深一致。
                note.Orb.Modulate = new Color(brightness, brightness, brightness, 1f);
            }

            var targetLayer = depth < 0f && note.PreviewBlend < 0.5f
                ? _backRenderLayer
                : _frontRenderLayer;
            if (targetLayer != null && note.Sprite.GetParent() != targetLayer)
            {
                note.Sprite.Reparent(targetLayer, keepGlobalTransform: false);
            }
        }
    }

    private static void UpdatePreviewMotionBlur(OrbitNote note, Vector2 position)
    {
        var motion = note.HasPreviousPosition
            ? note.PreviousPosition - position
            : Vector2.Zero;
        note.PreviousPosition = position;
        note.HasPreviousPosition = true;

        const float maxTrailLength = 14f;
        if (motion.LengthSquared() > maxTrailLength * maxTrailLength)
        {
            motion = motion.Normalized() * maxTrailLength;
        }

        var blurStrength = SmoothStep(note.PreviewBlend);
        var isVisible = blurStrength > 0.02f && motion.LengthSquared() > 0.08f;
        var scale = Math.Max(note.Sprite.Scale.X, 0.01f);
        var nearTrail = note.MotionBlurSprites[0];
        nearTrail.Visible = isVisible;
        nearTrail.Position = motion * 0.55f / scale;
        nearTrail.SelfModulate = new Color(0.72f, 0.88f, 1f, blurStrength * 0.16f);

        var farTrail = note.MotionBlurSprites[1];
        farTrail.Visible = isVisible;
        farTrail.Position = motion / scale;
        farTrail.SelfModulate = new Color(0.62f, 0.82f, 1f, blurStrength * 0.07f);
    }

    private static float UpdatePopScale(OrbitNote note, float delta)
    {
        if (note.PopElapsed < 0f)
        {
            return 1f;
        }

        note.PopElapsed += delta;
        if (note.PopElapsed < 0.16f)
        {
            return Mathf.Lerp(0f, 1.15f, SmoothStep(note.PopElapsed / 0.16f));
        }

        if (note.PopElapsed < 0.34f)
        {
            return Mathf.Lerp(1.15f, 1f, SmoothStep((note.PopElapsed - 0.16f) / 0.18f));
        }

        note.PopElapsed = -1f;
        return 1f;
    }

    private static float UpdateFadeInAlpha(OrbitNote note, float delta)
    {
        if (note.FadeInElapsed < 0f)
        {
            return 1f;
        }

        note.FadeInElapsed += delta;
        var alpha = SmoothStep(note.FadeInElapsed / NoteFadeInDuration);
        if (note.FadeInElapsed >= NoteFadeInDuration)
        {
            note.FadeInElapsed = -1f;
            return 1f;
        }

        return alpha;
    }

    private void ApplyPreviewAmount(int amount)
    {
        var availableNotes = _notes.Where(note => note.Sprite.Visible).ToList();
        if (amount <= 0 || amount > availableNotes.Count)
        {
            _previewNotes.Clear();
            return;
        }

        var retained = _previewNotes
            .Where(availableNotes.Contains)
            .Take(amount)
            .ToList();
        foreach (var note in availableNotes)
        {
            if (retained.Count == amount)
            {
                break;
            }

            if (!retained.Contains(note))
            {
                retained.Add(note);
            }
        }

        _previewNotes.Clear();
        _previewNotes.AddRange(retained);
    }

    private void UpdatePreviewCleanup(float delta)
    {
        if (_previewCleanupRemaining < 0f)
        {
            return;
        }

        if (_pendingChanges.Count > 0 || _gatherBatch != null || _explosionBatch != null)
        {
            return;
        }

        _previewCleanupRemaining -= delta;
        if (_previewCleanupRemaining <= 0f)
        {
            _previewRevision++;
            ClearPreview();
        }
    }

    private void ClearPreview()
    {
        _previewNotes.Clear();
        _previewCleanupRemaining = -1f;
    }

    private void UpdateCreatureBoundsMetrics()
    {
        if (_creature == null)
        {
            return;
        }

        var bounds = _creature.Visuals.GetNodeOrNull<Control>("%Bounds");
        FitTarget(bounds?.Size ?? _creature.Hitbox.Size);
    }

    internal void FitTarget(Vector2 boundsSize)
    {
        if (boundsSize.X <= 0f || boundsSize.Y <= 0f)
        {
            return;
        }

        _orbitRadius = new Vector2(
            Mathf.Clamp(boundsSize.X * 0.36f, 56f, 200f),
            Mathf.Clamp(boundsSize.Y * 0.13f, 24f, 72f));
        _previewHeight = Mathf.Clamp(boundsSize.Y * 0.6f + 32f, 108f, 280f);
    }

    private void SyncDisplayLayersToCreature()
    {
        if (_creature == null || !IsInstanceValid(_creature))
        {
            return;
        }

        var scale = _creature.Visuals.Scale;
        var position = _creature.VfxSpawnPosition;
        if (_backDisplayLayer != null && IsInstanceValid(_backDisplayLayer))
        {
            _backDisplayLayer.Scale = scale;
            _backDisplayLayer.GlobalPosition = position;
        }

        if (_frontDisplayLayer != null && IsInstanceValid(_frontDisplayLayer))
        {
            _frontDisplayLayer.Scale = scale;
            _frontDisplayLayer.GlobalPosition = position;
        }
    }

    private void AttachDisplayLayersToCreature()
    {
        if (_creature == null || _backDisplayLayer == null || _frontDisplayLayer == null)
        {
            return;
        }

        var visuals = _creature.Visuals;
        var visualParent = visuals.GetParent();
        if (visualParent == null)
        {
            return;
        }

        ConfigureLayerForVisuals(_backDisplayLayer, visuals);
        ConfigureLayerForVisuals(_frontDisplayLayer, visuals);

        _backDisplayLayer.Reparent(visualParent, keepGlobalTransform: true);
        visualParent.MoveChild(_backDisplayLayer, visuals.GetIndex());

        _frontDisplayLayer.Reparent(visualParent, keepGlobalTransform: true);
        visualParent.MoveChild(_frontDisplayLayer, visuals.GetIndex() + 1);
    }

    private static void ConfigureLayerForVisuals(CanvasItem layer, CanvasItem visuals)
    {
        layer.ZAsRelative = visuals.ZAsRelative;
        layer.ZIndex = visuals.ZIndex;
    }

    private static void ConfigureHdrViewport(SubViewport viewport)
    {
        viewport.UseHdr2D = true;
        viewport.TransparentBg = true;

        // 辉光强度/阈值/档位全部由场景里的 Environment 子资源配置（铁律一：不要在代码里
        // 覆盖场景美术基准值）。这里只兜底一个「场景漏配」的最小环境。
        var worldEnvironment = viewport.GetNode<WorldEnvironment>("WorldEnvironment");
        if (worldEnvironment.Environment == null)
        {
            worldEnvironment.Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Canvas,
                GlowEnabled = true
            };
        }
    }

    private void SetRenderActive(bool active)
    {
        var updateMode = active
            ? SubViewport.UpdateMode.Always
            : SubViewport.UpdateMode.Disabled;
        if (_backViewport != null)
        {
            _backViewport.RenderTargetUpdateMode = updateMode;
        }

        if (_frontViewport != null)
        {
            _frontViewport.RenderTargetUpdateMode = updateMode;
        }

        if (_backDisplayLayer != null)
        {
            _backDisplayLayer.Visible = active;
        }

        if (_frontDisplayLayer != null)
        {
            _frontDisplayLayer.Visible = active;
        }
    }

    private static void QueueFreeDetachedLayer(Node2D? layer)
    {
        if (layer != null && IsInstanceValid(layer) && !layer.IsQueuedForDeletion())
        {
            layer.QueueFree();
        }
    }

    private Vector2 GetOrbitPosition(float angle)
    {
        return new Vector2(
            Mathf.Cos(angle) * _orbitRadius.X,
            Mathf.Sin(angle) * _orbitRadius.Y);
    }

    private static float SmoothStep(float value)
    {
        value = Mathf.Clamp(value, 0f, 1f);
        return value * value * (3f - 2f * value);
    }

    private static float EaseOutCubic(float value)
    {
        value = 1f - Mathf.Clamp(value, 0f, 1f);
        return 1f - value * value * value;
    }

    private static Vector2 QuadraticBezier(Vector2 start, Vector2 control, Vector2 end, float progress)
    {
        var inverse = 1f - progress;
        return inverse * inverse * start +
               2f * inverse * progress * control +
               progress * progress * end;
    }

    private sealed class OrbitNote(
        Sprite2D sprite,
        Sprite2D[] motionBlurSprites,
        Color glowColor)
    {
        public Sprite2D Sprite { get; } = sprite;
        public Sprite2D[] MotionBlurSprites { get; } = motionBlurSprites;
        public Color GlowColor { get; } = glowColor;
        public ColorRect? Orb { get; init; }
        public float CurrentSlotOffset { get; set; }
        public float TargetSlotOffset { get; set; }
        public float PreviewBlend { get; set; }
        public float PreviewPhase { get; set; }
        public float VisualPhase { get; } = Rng.Chaotic.NextFloat(0f, Mathf.Tau);
        public float PopElapsed { get; set; }
        public float FadeInElapsed { get; set; }
        public Vector2 PreviousPosition { get; set; }
        public bool HasPreviousPosition { get; set; }
    }

    private sealed record ResourceVisualChange(
        int TargetAmount,
        int PreviewAmountAfter,
        int PreviewRevision);

    private sealed class GatherBatch(
        List<OrbitNote> newNotes,
        List<GatherParticle> particles)
    {
        public List<OrbitNote> NewNotes { get; } = newNotes;
        public List<GatherParticle> Particles { get; } = particles;
        public float Elapsed { get; set; }
    }

    private sealed record GatherParticle(
        Sprite2D Sprite,
        OrbitNote TargetNote,
        Vector2 Start,
        Vector2 Control,
        float StartScale,
        float Delay);

    private sealed class ExplosionBatch(List<ExplosionBurst> bursts)
    {
        public List<ExplosionBurst> Bursts { get; } = bursts;
        public float Elapsed { get; set; }
    }

    private sealed record ExplosionBurst(
        Sprite2D Note,
        Sprite2D Flash,
        Vector2 StartScale,
        Color StartModulate,
        List<ExplosionParticle> Particles);

    private sealed record ExplosionParticle(
        Sprite2D Sprite,
        Vector2 Start,
        Vector2 Velocity,
        float StartScale);
}