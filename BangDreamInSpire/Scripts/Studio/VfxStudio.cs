#if TOOLS
using System.Text.Json;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Mechanics.Break;
using BangDreamInSpire.Scripts.Nodes.MegeScript;
using BangDreamInSpire.Scripts.Nodes.VFX;
using Godot;

namespace BangDreamInSpire.Scripts.Studio;

public partial class VfxStudio : Node2D
{
    private StageSettings _settings = null!;
    private StageLayout _layout = null!;
    private readonly List<(Cue Cue, Func<CanvasItem> Create, PackedScene? Impact)> _events = [];
    private readonly List<CanvasItem> _instances = [];
    private int _next;
    private double _time;
    private bool _step;

    public override void _Ready()
    {
        try
        {
            GetWindow().ContentScaleSize = new Vector2I(1920, 1080);
            GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
            ProcessMode = ProcessModeEnum.Always;
            foreach (var child in GetChildren())
                child.ProcessMode = ProcessModeEnum.Pausable;
            _settings = StageSettings.Read();
            _layout = new StageLayout(this, _settings);
            foreach (var cue in _settings.Timeline.OrderBy(c => c.At))
            {
                var create = cue.Clip?.Prepare() ?? LoadFactory(cue.Effect!);
                _events.Add((cue, create, cue.OnHit == null ? null : LoadEffect(cue.OnHit)));
            }
            // 非 60 FPS 录制时，物理帧抖动补偿会把图集的换帧点推迟一帧。
            if (_settings.FixedFps > 0) Engine.PhysicsTicksPerSecond = _settings.FixedFps;
            Engine.TimeScale = _settings.Speed;
            GD.Print($"[studio] ready {GetViewportRect().Size} HDR={GetViewport().UseHdr2D}");
            PlayDueEvents();
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private static Func<CanvasItem> LoadFactory(string effect)
    {
        var scene = LoadEffect(effect);
        return () => scene.Instantiate<CanvasItem>();
    }

    private static PackedScene LoadEffect(string effect)
    {
        var path = effect.StartsWith("res://", StringComparison.Ordinal)
            ? effect : $"res://BangDreamInSpire/scenes/vfx/{effect}.tscn";
        return GD.Load<PackedScene>(path) ?? throw new ArgumentException(path);
    }

    public override void _Process(double delta)
    {
        if (GetTree().Paused) return;
        try
        {
            _time += delta;
            if (_settings.Loop && _time >= _settings.Duration)
                Restart();
            PlayDueEvents();
            if (_step)
            {
                _step = false;
                // Tween 在节点处理之后更新，等下一帧开始再暂停。
                GetTree().ProcessFrame += PauseAfterStep;
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private void PauseAfterStep()
    {
        GetTree().ProcessFrame -= PauseAfterStep;
        GetTree().Paused = true;
    }

    private void Fail(Exception ex)
    {
        GD.PushError($"[studio] {ex}");
        SetProcess(false);
        foreach (var instance in _instances)
            if (IsInstanceValid(instance) && !instance.IsInsideTree()) instance.Free();
        GetTree().Quit(1);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.Space: GetTree().Paused = !GetTree().Paused; break;
            case Key.Right: _step = true; GetTree().Paused = false; break;
            case Key.R: Restart(); GetTree().Paused = false; break;
            case Key.F5:
                GetTree().Paused = false;
                GetTree().ReloadCurrentScene();
                break;
            case Key.B: Toggle("background"); break;
            case Key.P: Toggle("player"); break;
            case Key.E: Toggle("enemies"); break;
            case Key.U: Toggle("ui"); break;
            case Key.G: Toggle("guides"); break;
            case Key.H: Toggle("hand"); break;
            case Key.I: Toggle("intents"); break;
            case Key.L: Toggle("bars"); break;
            case Key.S: Toggle("slots"); break;
            case Key.Minus: Engine.TimeScale = Math.Max(0.125, Engine.TimeScale / 2); break;
            case Key.Equal: Engine.TimeScale = Math.Min(4, Engine.TimeScale * 2); break;
        }
    }

    private void Toggle(string name)
    {
        var layer = _layout.Layer(name);
        layer.Visible = !layer.Visible;
    }

    private void Restart()
    {
        foreach (var instance in _instances)
            if (IsInstanceValid(instance)) instance.Free();
        _instances.Clear();
        _time = 0;
        _next = 0;
    }

    private void PlayDueEvents()
    {
        while (_next < _events.Count && _events[_next].Cue.At <= _time + 0.000001)
        {
            var (cue, create, impact) = _events[_next++];
            Spawn(cue, create, impact);
        }
    }

    private void Spawn(Cue cue, Func<CanvasItem> create, PackedScene? impact)
    {
        var layer = _layout.Layer(cue.Layer);
        var start = _layout.Point(cue.From);
        var target = _layout.Point(cue.Target);
        if (cue.Layer is not ("front" or "back" or "overlay"))
            throw new ArgumentException($"未知特效层 {cue.Layer}");
        var effect = create();
        _instances.Add(effect);
        var point = layer.ToLocal(target);
        if (effect is Node2D node)
        {
            node.Position = point;
            node.Scale *= cue.Scale;
        }
        else if (effect is NWeaknessBreakVfx weakness)
            weakness.ConfigurePreview(point, _layout.Size(cue.Target));
        else if (effect is Control control)
            control.Position = point;
        if (effect is Control ui) ui.Scale *= cue.Scale;
        ApplyOverrides(effect, cue.Set);
        if (effect is Node2D vfx) Configure(vfx, cue, start, target);
        // 舞台没有战斗句柄持有命中上下文，实例退出时即可释放。
        if (effect is NBangDreamFlyingVfx projectile)
            projectile.TreeExited += projectile.Context.Free;
        if (impact != null)
        {
            if (effect is not NBangDreamFlyingVfx flying)
                throw new ArgumentException("on_hit 需要具有命中信号的飞行特效");
            var next = new Cue { Effect = cue.OnHit!, From = cue.From, Target = cue.Target, Layer = cue.Layer };
            flying.HitTriggered += _ =>
            {
                try { Spawn(next, () => impact.Instantiate<CanvasItem>(), null); }
                catch (Exception ex) { Fail(ex); }
            };
        }
        layer.AddChild(effect);
        foreach (var path in cue.Hide)
        {
            if (path.StartsWith('/') || path.Split('/').Contains(".."))
                throw new ArgumentException(path);
            // 动画可能重新设置 Visible，使用渲染层遮蔽才能整轮比较。
            effect.GetNode<CanvasItem>(path).VisibilityLayer = 0;
        }
        if (effect is NLingeredOrbitVfx orbit)
        {
            orbit.FitTarget(_layout.Size(cue.Target));
            orbit.Initialize(orbit.PreviewAmount);
            orbit.GetNode<Node2D>("%BackDisplay").Reparent(_layout.Layer("back"));
        }
        GD.Print($"[studio] t={_time:F3} {cue.Effect ?? "clip"} {start} -> {target}");
    }

    private void Configure(Node2D effect, Cue cue, Vector2 start, Vector2 target)
    {
        var angle = (target - start).Angle();
        switch (effect)
        {
            case BangDreamCardTrailVfx trail:
                trail.ConfigureStage(start, target);
                break;
            case MusicNoteFlyingVfx note:
                note.SetPath(start, target);
                note.HitTriggered += _ => GD.Print($"[studio] hit t={_time:F3}");
                break;
            case SurgeWaveVfx wave:
                var chord = _layout.Point("player") + SoundWaveChord.AnchorOffset;
                var relay = cue.From != "player";
                var source = relay ? SurgeWaveVfx.RelayOrigin(start, target, _layout.Size(cue.From).X) : chord;
                wave.FitTarget(_layout.Size(cue.Target));
                wave.Configure(source, target, chord, cue.Index, cue.Hits, relay, cue.Charge, SurgeWaveVfx.HitWaitStandard);
                break;
            case SurgeHitVfx hit:
                var origin = cue.From == "player" ? start + SoundWaveChord.AnchorOffset : start;
                hit.ConfigureStage(target, _layout.Point("player"), (target - origin).Angle(), cue.Index,
                    cue.Index == cue.Hits - 1, cue.Echoes ?? SoundWaveEcho.MaxNotes);
                hit.FitTarget(_layout.Size(cue.Target));
                break;
            case OscillationWaveVfx wave:
                wave.ConfigureTargets(start, _layout.EnemyTargets, cue.Charge, OscillationWaveVfx.FrontTravelSeconds);
                break;
            case OscillationHitVfx hit:
                hit.ConfigureHit(target, start, _layout.Size(cue.Target), cue.Echoes ?? 1);
                break;
            case TouchKeyShadowlessCastVfx cast:
                cast.ConfigureCast(start, target, cue.Charge);
                break;
            case TouchKeyShadowlessHitVfx hit:
                hit.ConfigureStage(1, angle);
                hit.FitTarget(_layout.Size(cue.Target));
                break;
            case TouchKeyShadowlessEchoVfx echo:
                echo.ConfigureStage(start - target + TouchKeyShadowlessEchoVfx.CasterAnchorLift);
                break;
            case PerformBodyVfx body:
                body.ConfigureBody(target, _layout.Size(cue.Target));
                break;
            case IPerformSlotVfx slot:
                slot.ConfigureSlot(new(160, 50), effect.Transform);
                break;
            case PerformFlashVfx flash:
                flash.ConfigureSlot(new(160, 50), effect.Transform);
                break;
        }
    }

    private static void ApplyOverrides(CanvasItem effect, Dictionary<string, JsonElement> values)
    {
        if (values.Count == 0) return;
        const int exported = (int)(PropertyUsageFlags.ScriptVariable | PropertyUsageFlags.Editor);
        var properties = effect.GetPropertyList().Where(p => (p["usage"].AsInt32() & exported) == exported)
            .ToDictionary(p => p["name"].AsString(), p => (Variant.Type)p["type"].AsInt32());
        foreach (var (name, value) in values)
        {
            if (!properties.TryGetValue(name, out var type) || name is "Play" or "LoopPreview")
                throw new ArgumentException($"{effect.Name} 未提供参数 {name}");
            Variant setting = type switch
            {
                Variant.Type.Int => value.GetInt32(),
                Variant.Type.Float => value.GetDouble(),
                Variant.Type.Bool => value.GetBoolean(),
                Variant.Type.String => value.GetString()!,
                _ => throw new ArgumentException($"{name} 不支持类型 {type}")
            };
            effect.Set(name, setting);
        }
    }
}
#endif
