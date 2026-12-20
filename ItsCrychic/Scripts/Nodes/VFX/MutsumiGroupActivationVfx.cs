using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Interfaces.Mechanics;
using BangDreamInSpire.Scripts.Utils;
using BangDreamInSpire.Scripts.Utils.Infos;
using Godot;
using ItsCrychic.Scripts.Utils;

namespace ItsCrychic.Scripts.Nodes.VFX;

/// <summary>解开的和弦只在本组回亮。多和弦牌允许同时播放多组。</summary>
[Tool]
public partial class MutsumiGroupActivationVfx : Node2D, IPerformAreaActivationVisual
{
    public const string NodeName = "GroupActivationVfx";
    public const float OneShotLifeTimeSeconds = 0.36f;
    public Node2D View => this;
    public float OneShotLifeTime => OneShotLifeTimeSeconds;

    private sealed class Pulse(PerformActivationGroup state)
    {
        public readonly PerformActivationGroup State = state;
        public float Elapsed;
    }

    private readonly List<Pulse> _pulses = [];
    private readonly Vector2[] _corners = new Vector2[4];
    private IReadOnlyList<PerformActivationGroup> _active = [];
    private Tween? _previewTween;

    [Export]
    public bool Play
    {
        get => false;
        set { if (value) Replay(); }
    }

    [Export] public bool LoopPreview { get; set; } = true;

    [Export(PropertyHint.Flags, "C,D,F,G")]
    public PerformChord PreviewChords { get; set; } = PerformChord.C;

    public override void _Ready()
    {
        if (VfxPreviewSupport.IsPreviewRun(this)) Replay();
    }

    public void SetActive(IReadOnlyList<PerformActivationGroup> groups)
    {
        _active = groups;
        QueueRedraw();
    }

    public void PlayOneShot(PerformActivationGroup group)
    {
        _pulses.Add(new Pulse(group));
        SetProcess(true);
        QueueRedraw();
    }

    public void Clear()
    {
        _pulses.Clear();
        SetActive([]);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        for (var index = _pulses.Count - 1; index >= 0; index--)
        {
            var pulse = _pulses[index];
            pulse.Elapsed += (float)delta;
            if (pulse.Elapsed >= OneShotLifeTime) _pulses.RemoveAt(index);
        }

        if (_pulses.Count == 0) SetProcess(false);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (VfxPreviewSupport.IsPreview(this))
        {
            foreach (var group in _active)
            {
                var color = PerformChordColors.ColorOf(group.Group);
                foreach (var row in group.Rows)
                    PerformRowShape.Fill(this, row.Rect, group.Mirrored, row.Tilt, new Color(color, 0.6f), _corners);
            }
        }

        foreach (var pulse in _pulses)
        {
            const float highlightDelay = 0.06f;
            if (pulse.Elapsed <= highlightDelay) continue;
            var progress = (pulse.Elapsed - highlightDelay) / (OneShotLifeTime - highlightDelay);
            var color = PerformChordColors.ColorOf(pulse.State.Group).Lightened(0.38f);
            var intensity = Mathf.Sin(Mathf.Pi * progress);
            foreach (var row in pulse.State.Rows)
            {
                PerformRowShape.GetCorners(row.Rect, pulse.State.Mirrored, row.Tilt, _corners);
                DrawColoredPolygon(_corners, new Color(color, 0.13f * intensity));
                var outer = _corners[pulse.State.Mirrored ? 1 : 0];
                var inner = _corners[pulse.State.Mirrored ? 0 : 1];
                var tail = outer.Lerp(inner, Mathf.Max(0f, progress * 1.5f - 0.5f));
                var head = outer.Lerp(inner, Mathf.Min(1f, progress * 1.5f));
                DrawLine(tail, head, new Color(color, intensity), 1.4f, true);
            }
        }
    }

    public void Replay()
    {
        VfxPreviewSupport.CenterForPreview(this);
        _previewTween?.Kill();
        Clear();
        var active = new List<PerformActivationGroup>();
        foreach (var group in MutsumiPlaylistFreezeVfx.BuildPreviewGroups(1))
        {
            if ((PreviewChords & group.Group) == 0) continue;
            var row = group.Rows[0] with { Tilt = 0f };
            var state = new PerformActivationGroup(group.Group, [row], Vector2.Zero, Vector2.Zero, group.Mirrored);
            active.Add(state);
            PlayOneShot(state);
        }

        SetActive(active);
        if (!LoopPreview || !VfxPreviewSupport.IsPreviewRun(this)) return;
        _previewTween = CreateTween();
        _previewTween.TweenInterval(1.5);
        _previewTween.TweenCallback(Callable.From(Replay));
    }
}
