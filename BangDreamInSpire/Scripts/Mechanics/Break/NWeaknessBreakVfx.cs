using BangDreamInSpire.Scripts.Utils;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Helpers;

namespace BangDreamInSpire.Scripts.Mechanics.Break;

/// <summary>目标身上的破绽与弱点击破视觉，支持刷新、淡出和 Hover 提示。</summary>
public sealed partial class NWeaknessBreakVfx : Control
{
    /// <summary>固定节点名，用于复用。</summary>
    public const string NodeName = "WeaknessBreakVfx";

    /// <summary>本地碎裂纹理。</summary>
    private const string CrackTexturePath =
        "res://BangDreamInSpire/images/vfx/weakness_break/weakness_break_cracks.png";

    /// <summary>本体碎片闪光。</summary>
    private const string ShatterTexturePath =
        "res://images/vfx/vfx_rock_shatter/vfx_rock_shatter_shine_01.png";

    /// <summary>本体放射尖刺：击破瞬间「碎」的读法。</summary>
    private const string StreakTexturePath =
        "res://images/vfx/common/common_outward_streaks.png";

    private const float StripHeight = 24f;
    private const float BadgeRadius = 9f;
    private const float BadgeSpacing = 30f;
    private const float StackCrackAlpha = 0.45f;
    /// <summary>叠到 3 层时裂纹交汇成「将碎未碎」的网，亮度随之抬一档。</summary>
    private const float StackCrackAlphaFull = 0.7f;
    private const float CrackWidth = 3.5f;
    private const float CrackTipWidth = 1.6f;
    private const float CrackMaxLength = 90f;
    private const float CrackLengthRatio = 0.6f;
    private const float CrackGrowDuration = 0.12f;
    private const float BrokenHoldMin = 0.18f;
    private const float BrokenHoldMax = 0.42f;
    private const float BrokenEnterAlpha = 0.75f;
    private const float BrokenEnterDuration = 0.105f;
    /// <summary>入场与保持之间的过渡：缺了它碎裂图会在入场末帧硬跳到保持值。</summary>
    private const float BrokenSettleDuration = 0.12f;
    private const float ShatterDuration = 0.135f;
    private const float StreakDuration = 0.20f;
    private const float StreakSizeRatio = 1.3f;
    private const float CrackMinSize = 180f;
    private const float CrackMaxSize = 320f;
    private const float FadeOutDuration = 0.35f;
    private const float PulseAngularSpeed = 5.2f;
    private const float PipBeatOffsetSeconds = 0.15f;
    private const int StackCrackPointCount = 6;

    /// <summary>一次性段的总时长：_Process 的 animating 判据与之一致。</summary>
    private static readonly float OneShotDuration =
        Mathf.Max(BrokenEnterDuration + ShatterDuration, StreakDuration);

    private static readonly Color NormalOutline = new("#102434");
    private static readonly Color NormalBody = new("#8fd4ff");
    private static readonly Color NormalCore = new("#f2fbff");
    private static readonly Color CrackLine = new("#eaf9ff");
    /// <summary>裂纹暗底：纯亮线落在浅色敌人身上会发虚。</summary>
    private static readonly Color CrackShadow = new("#0d1b2a");
    private static readonly Color BrokenOutline = new("#2a0b12");
    private static readonly Color BrokenBody = new("#ff5a6e");
    private static readonly Color BrokenCore = new("#ffe0a6");
    private static readonly Color BrokenTint = new("#ffc2ca");

    private NCreature? _ownerNode;
    private Creature? _creature;
    private Tween? _fadeTween;
    private Texture2D? _crackTexture;
    private Texture2D? _shatterTexture;
    private Texture2D? _streakTexture;
    private Sprite2D? _crackSprite;
    private Sprite2D? _shatterSprite;
    private Sprite2D? _streakSprite;
    private int _stacks;
    private bool _broken;
    private bool _fading;
    private float _pulsePhase;
    private float _enterElapsed = float.MaxValue;
    private float _hitboxWidth = 72f;
    private float _hitboxHeight = 60f;
    private bool _previewMode;
    private float _previewTimer = -1f;
    private int _previewPhase = -1;

    public int Stacks => _stacks;

    public bool IsBroken => _broken;

    /// <summary>同步目标状态，必要时创建、刷新或淡出。</summary>
    public static void Sync(Creature? creature)
    {
        if (creature == null)
        {
            return;
        }

        var node = NCombatRoom.Instance?.GetCreatureNode(creature);
        if (node == null || !IsInstanceValid(node))
        {
            // 节点未构建时等待下次状态变化。
            return;
        }

        var stacks = creature.GetPowerAmount<WeaknessBreakPower>();
        var broken = creature.GetPower<WeakPointBreakPower>() != null;
        var existing = node.GetNodeOrNull<NWeaknessBreakVfx>(NodeName);

        if (stacks <= 0 && !broken)
        {
            existing?.FadeOut();
            return;
        }

        if (existing == null || existing.IsQueuedForDeletion())
        {
            existing = Create(node, creature);
        }

        existing.Refresh(stacks, broken);
    }

    private static NWeaknessBreakVfx Create(NCreature node, Creature creature)
    {
        var vfx = new NWeaknessBreakVfx
        {
            Name = NodeName,
            _ownerNode = node,
            _creature = creature,
            // Pass 保留 Hover，但不拦截点击与拖拽。
            MouseFilter = MouseFilterEnum.Pass,
            FocusMode = FocusModeEnum.None,
        };
        node.AddChild(vfx);
        return vfx;
    }

    internal void ConfigurePreview(Vector2 center, Vector2 size)
    {
        _previewMode = true;
        MouseFilter = MouseFilterEnum.Ignore;
        _hitboxWidth = size.X;
        _hitboxHeight = size.Y;
        Size = new Vector2(_hitboxWidth, StripHeight);
        Position = center - new Vector2(_hitboxWidth * 0.5f, StripHeight + _hitboxHeight * 0.55f);
        _previewTimer = 0f;
    }

    public override void _Ready()
    {
        if (VfxPreviewSupport.IsPreviewRun(this) && _ownerNode == null)
            ConfigurePreview(GetViewportRect().Size * 0.5f, new(120f, 140f));

        // 独立预览没有游戏的预加载缓存。
        _crackTexture = _previewMode ? GD.Load<Texture2D>(CrackTexturePath)
            : BangDreamPreloadManager.GetTexture2D(CrackTexturePath);
        _shatterTexture = _previewMode ? GD.Load<Texture2D>(ShatterTexturePath)
            : BangDreamPreloadManager.GetTexture2D(ShatterTexturePath);
        _streakTexture = _previewMode ? GD.Load<Texture2D>(StreakTexturePath)
            : BangDreamPreloadManager.GetTexture2D(StreakTexturePath);

        // 黑底碎裂图使用加法混合。
        _crackSprite = CreateAdditiveSprite("CrackOverlay", _crackTexture);
        _shatterSprite = CreateAdditiveSprite("ShatterFlash", _shatterTexture);
        _streakSprite = CreateAdditiveSprite("BreakStreaks", _streakTexture);
        // 裂纹网顶端会伸进条带，压在层数点之上会把菱形洗白。
        if (_crackSprite != null)
        {
            _crackSprite.ShowBehindParent = true;
        }

        MouseEntered += OnMouseEntered;
        MouseExited += OnMouseExited;

        LayoutFromHitbox();
    }

    /// <summary>创建加法混合贴图节点。</summary>
    private Sprite2D? CreateAdditiveSprite(string name, Texture2D? texture)
    {
        if (texture == null) return null;

        var sprite = new Sprite2D
        {
            Name = name,
            Texture = texture,
            Centered = true,
            Visible = false,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add }
        };
        AddChild(sprite);
        return sprite;
    }

    /// <summary>将碎裂与闪光对齐身体中心。</summary>
    private void UpdateBrokenSprites()
    {
        if (!_broken)
        {
            // 非弱点击破不显示整块碎裂图。
            if (_crackSprite != null) _crackSprite.Visible = false;
            if (_shatterSprite != null) _shatterSprite.Visible = false;
            if (_streakSprite != null) _streakSprite.Visible = false;
            return;
        }

        var bodyCenter = new Vector2(Size.X * 0.5f, Size.Y + _hitboxHeight * 0.45f);
        var crackSize = Mathf.Clamp(_hitboxWidth * 0.9f, CrackMinSize, CrackMaxSize);

        if (_crackSprite?.Texture is { } crackTexture)
        {
            float alpha;
            var scale = 1f;
            if (_enterElapsed < BrokenEnterDuration)
            {
                var t = Mathf.Clamp(_enterElapsed / BrokenEnterDuration, 0f, 1f);
                alpha = Mathf.Lerp(0f, BrokenEnterAlpha, 1f - Mathf.Pow(1f - t, 3f));
                scale = Mathf.Lerp(0.85f, 1.05f, t);
            }
            else
            {
                var pulse = 0.5f + 0.5f * Mathf.Sin(_pulsePhase);
                var settle = Mathf.Clamp(
                    (_enterElapsed - BrokenEnterDuration) / BrokenSettleDuration, 0f, 1f);
                alpha = Mathf.Lerp(
                    BrokenEnterAlpha, Mathf.Lerp(BrokenHoldMin, BrokenHoldMax, pulse), settle);
                scale = Mathf.Lerp(1.05f, 1f, settle);
            }

            _crackSprite.Position = bodyCenter;
            _crackSprite.Scale = Vector2.One * (crackSize * scale / Mathf.Max(crackTexture.GetWidth(), 1f));
            _crackSprite.Modulate = new Color(BrokenTint, alpha);
            _crackSprite.Visible = true;
        }

        if (_shatterSprite?.Texture is { } shatterTexture)
        {
            var active = _enterElapsed < ShatterDuration;
            _shatterSprite.Visible = active;
            if (active)
            {
                var t = Mathf.Clamp(_enterElapsed / ShatterDuration, 0f, 1f);
                var size = crackSize * Mathf.Lerp(0.85f, 1f, t);
                _shatterSprite.Position = bodyCenter;
                _shatterSprite.Scale = Vector2.One * (size / Mathf.Max(shatterTexture.GetWidth(), 1f));
                _shatterSprite.Rotation = Mathf.DegToRad(10f * t);
                _shatterSprite.Modulate = new Color(1f, 0.62f, 0.68f, 0.9f * (1f - t));
            }
        }

        if (_streakSprite?.Texture is { } streakTexture)
        {
            var active = _enterElapsed < StreakDuration;
            _streakSprite.Visible = active;
            if (active)
            {
                var t = Mathf.Clamp(_enterElapsed / StreakDuration, 0f, 1f);
                var ease = 1f - Mathf.Pow(1f - t, 3f);
                var size = crackSize * StreakSizeRatio * Mathf.Lerp(0.78f, 1f, ease);
                _streakSprite.Position = bodyCenter;
                _streakSprite.Scale = Vector2.One * (size / Mathf.Max(streakTexture.GetWidth(), 1f));
                _streakSprite.Modulate = new Color(1f, 0.86f, 0.9f, 0.8f * (1f - t) * (1f - t));
            }
        }
    }

    public override void _ExitTree()
    {
        if (!_previewMode) NHoverTipSet.Remove(this);
        KillFadeTween();
    }

    public override void _Process(double delta)
    {
        if (_fading)
        {
            return;
        }

        // 静止时跳过重绘。
        var animating = _broken || _previewMode || _enterElapsed < OneShotDuration;
        if (!animating)
        {
            SetProcess(false);
            QueueRedraw();
            return;
        }

        // 预览也推进一次性计时与脉冲。
        if (_enterElapsed < OneShotDuration)
        {
            _enterElapsed += (float)delta;
        }

        if (_broken)
        {
            _pulsePhase += (float)delta * PulseAngularSpeed;
        }

        if (_previewMode)
        {
            AdvancePreview(delta);
        }

        UpdateBrokenSprites();
        QueueRedraw();
    }

    /// <summary>按层数刷新，进入弱点击破时重置计时。</summary>
    public void Refresh(int stacks, bool broken)
    {
        var enteringBreak = broken && !_broken;
        var clamped = Mathf.Clamp(stacks, 0, BreakConst.MaxStacks);
        var stackedUp = clamped > _stacks;
        _stacks = clamped;
        _broken = broken;
        _fading = false;
        KillFadeTween();
        Modulate = Colors.White;
        Visible = true;

        // 只有叠层才重放裂纹生长；减层不该让剩下的裂纹再长一遍。
        if (enteringBreak || stackedUp)
        {
            _enterElapsed = 0f;
        }

        if (enteringBreak)
        {
            _pulsePhase = 0f;
        }

        LayoutFromHitbox();
        SetProcess(true);
        if (_crackSprite != null)
        {
            _crackSprite.Visible = _broken;
        }

        UpdateBrokenSprites();
        QueueRedraw();
    }

    /// <summary>淡出后自毁，可被刷新打断。</summary>
    public void FadeOut()
    {
        if (_fading || IsQueuedForDeletion())
        {
            return;
        }

        _fading = true;
        SetProcess(false);
        if (!_previewMode) NHoverTipSet.Remove(this);
        KillFadeTween();

        if (!IsInsideTree())
        {
            QueueFree();
            return;
        }

        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(this, "modulate:a", 0f, FadeOutDuration);
        _fadeTween.TweenCallback(Callable.From(FreeSelf));
    }

    private void FreeSelf()
    {
        _fadeTween = null;
        if (IsInstanceValid(this))
        {
            QueueFree();
        }
    }

    private void KillFadeTween()
    {
        if (_fadeTween != null && IsInstanceValid(_fadeTween))
        {
            _fadeTween.Kill();
        }

        _fadeTween = null;
    }

    /// <summary>循环预览各层数与弱点击破。</summary>
    private void AdvancePreview(double delta)
    {
        _previewTimer += (float)delta;
        var phase = (int)(_previewTimer / 1.2f) % 5;
        if (phase == _previewPhase) return;

        _previewPhase = phase;
        switch (phase)
        {
            case 0:
                Refresh(1, false);
                break;
            case 1:
                Refresh(2, false);
                break;
            case 2:
                Refresh(3, false);
                break;
            case 3:
                Refresh(BreakConst.MaxStacks, true);
                break;
            default:
                _stacks = 0;
                _broken = false;
                _enterElapsed = float.MaxValue;
                QueueRedraw();
                break;
        }
    }

    /// <summary>沿命中框上缘布局。</summary>
    private void LayoutFromHitbox()
    {
        if (_previewMode)
        {
            // 预览位置固定，不跟随命中框。
            return;
        }

        var hitbox = _ownerNode?.Hitbox;
        var hitboxWidth = hitbox?.Size.X ?? 0f;
        var hitboxHeight = hitbox?.Size.Y ?? 0f;
        _hitboxWidth = hitboxWidth > 24f ? hitboxWidth : 72f;
        _hitboxHeight = hitboxHeight > 24f ? hitboxHeight : 60f;

        var left = hitbox?.Position.X ?? 0f;
        var top = hitbox?.Position.Y ?? 0f;

        Position = new Vector2(left + (hitboxWidth - _hitboxWidth) * 0.5f, top - StripHeight - 6f);
        Size = new Vector2(_hitboxWidth, StripHeight);
    }

    private void OnMouseEntered()
    {
        if (_fading)
        {
            return;
        }

        var tips = CollectHoverTips();
        if (tips.Count == 0)
        {
            return;
        }

        NHoverTipSet.CreateAndShow(this, tips, HoverTip.GetHoverTipAlignment(this, 0.5f));
    }

    private void OnMouseExited()
    {
        NHoverTipSet.Remove(this);
    }

    /// <summary>能力同款的 tips：破绽本身 + （处于弱点击破时）弱点击破状态。</summary>
    private List<IHoverTip> CollectHoverTips()
    {
        var tips = new List<IHoverTip>();
        var creature = _creature;
        if (creature == null)
        {
            return tips;
        }

        if (creature.GetPower<WeaknessBreakPower>() is { } weaknessBreak)
        {
            tips.Add(HoverTipFactory.FromPower(weaknessBreak));
        }

        if (creature.GetPower<WeakPointBreakPower>() is { } weakPointBreak)
        {
            tips.Add(HoverTipFactory.FromPower(weakPointBreak));
        }

        return tips;
    }

    public override void _Draw()
    {
        if (_stacks <= 0 && !_broken)
        {
            return;
        }

        DrawPips();

        // 弱点击破时碎裂/闪光是 Sprite2D（加法混合），这里只画层数点。
        if (!_broken)
        {
            DrawStackCracks();
        }
    }

    /// <summary>命中框上缘的层数点：1–3 层为冷白，弱点击破时为 4 枚红色。</summary>
    private void DrawPips()
    {
        var count = _broken ? BreakConst.MaxStacks : Mathf.Clamp(_stacks, 1, BreakConst.MaxStacks);
        var centerY = Size.Y * 0.5f;
        var centerX = Size.X * 0.5f;
        var body = _broken ? BrokenBody : NormalBody;
        var core = _broken ? BrokenCore : NormalCore;
        var outline = _broken ? BrokenOutline : NormalOutline;

        for (var i = 0; i < count; i++)
        {
            var pop = 1f;
            if (_enterElapsed < CrackGrowDuration)
            {
                // 叠层 / 进入击破时 0.12s 的 pop。
                pop += 0.25f * Mathf.Sin(Mathf.Clamp(_enterElapsed / CrackGrowDuration, 0f, 1f) * Mathf.Pi);
            }
            else if (_broken)
            {
                // 击破常驻：四枚菱形依次心跳，把「处于击破」与静态贴花区分开。
                var beat = Mathf.Sin(_pulsePhase - i * PipBeatOffsetSeconds * PulseAngularSpeed);
                pop += 0.16f * Mathf.Pow(Mathf.Max(beat, 0f), 6f);
            }

            var offset = (i - (count - 1) * 0.5f) * BadgeSpacing;
            var center = new Vector2(centerX + offset, centerY);
            DrawColoredPolygon(Diamond(center, (BadgeRadius + 2.5f) * pop), outline);
            DrawColoredPolygon(Diamond(center, (BadgeRadius + 0.5f) * pop), body);
            DrawCircle(center, BadgeRadius * 0.45f * pop, core);
        }
    }

    /// <summary>1–3 层：每层一条从破绽点爬进身体的细裂纹（主干 + 一个分叉）。</summary>
    private void DrawStackCracks()
    {
        var bodyTop = Size.Y + 2f;
        var bodyCenterX = Size.X * 0.5f;
        var count = Mathf.Clamp(_stacks, 1, BreakConst.MaxStacks);
        var length = Mathf.Min(CrackMaxLength, _hitboxHeight * CrackLengthRatio);
        var alpha = Mathf.Lerp(StackCrackAlpha, StackCrackAlphaFull, (count - 1) / 2f);
        // 新叠层时裂纹从破绽点往身体里爬一遍，而不是整条瞬间出现。
        var grow = Mathf.Clamp(_enterElapsed / CrackGrowDuration, 0f, 1f);
        if (grow < 0.05f)
        {
            return;
        }

        for (var stack = 0; stack < count; stack++)
        {
            var seedOffset = stack * 0.37f;
            var startX = bodyCenterX + Mathf.Sin(seedOffset * Mathf.Tau) * Size.X * 0.28f;
            var points = new Vector2[StackCrackPointCount];
            for (var i = 0; i < StackCrackPointCount; i++)
            {
                var t = (float)i / (StackCrackPointCount - 1) * grow;
                var wobble = Mathf.Sin((seedOffset + t * 2.4f) * Mathf.Tau) * 8f;
                points[i] = new Vector2(
                    Mathf.Lerp(startX, bodyCenterX + (seedOffset - 0.5f) * 18f, t) + wobble,
                    bodyTop + t * length);
            }

            // 先铺暗底再画亮线：分段收细，读成「裂进去」而不是一根白棍。
            for (var i = 0; i < points.Length - 1; i++)
            {
                var width = Mathf.Lerp(CrackWidth, CrackTipWidth, (i + 0.5f) / (points.Length - 1));
                DrawLine(points[i], points[i + 1], new Color(CrackShadow, alpha * 0.5f), width + 2.5f, true);
            }

            for (var i = 0; i < points.Length - 1; i++)
            {
                var width = Mathf.Lerp(CrackWidth, CrackTipWidth, (i + 0.5f) / (points.Length - 1));
                DrawLine(points[i], points[i + 1], new Color(CrackLine, alpha), width, true);
            }

            // 分叉
            var branch = Mathf.Clamp((grow - 0.5f) * 2f, 0f, 1f);
            if (branch > 0f)
            {
                var fork = points[2] + new Vector2(12f - stack * 4f, -6f) * branch;
                DrawLine(points[2], fork, new Color(CrackShadow, alpha * 0.4f), 4f, true);
                DrawLine(points[2], fork, new Color(CrackLine, alpha * 0.75f), 1.8f, true);
            }
        }
    }

    private static Vector2[] Diamond(Vector2 center, float radius)
    {
        return
        [
            center + new Vector2(0f, -radius),
            center + new Vector2(radius, 0f),
            center + new Vector2(0f, radius),
            center + new Vector2(-radius, 0f),
        ];
    }
}
