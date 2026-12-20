#if TOOLS
using BangDreamInSpire.Scripts.Interfaces.CharacterAugment;
using BangDreamInSpire.Scripts.Nodes;
using Godot;

namespace BangDreamInSpire.Scripts.Studio;

internal sealed class StageLayout
{
    private static readonly Vector2 Center = new(960, 540);
    private readonly Dictionary<string, Vector2> _anchors = new() { ["screen"] = Center };
    private readonly Dictionary<string, Node2D> _layers;
    private readonly Dictionary<string, Vector2> _sizes = new();
    private readonly Node2D _world;
    private readonly Node2D _ui;
    private readonly Node2D _guides;

    public StageLayout(Node2D stage, StageSettings settings, IPerformScheme? performScheme)
    {
        _world = stage.GetNode<Node2D>("CombatSceneContainer");
        _world.Scale = Vector2.One * settings.Zoom;
        _world.Position = Center * (1 - settings.Zoom) + settings.Offset;
        _ui = stage.GetNode<Node2D>("CombatUi");
        _guides = stage.GetNode<Node2D>("Guides");
        _layers = new()
        {
            ["background"] = _world.GetNode<Node2D>("BgContainer"),
            ["back"] = _world.GetNode<Node2D>("BackCombatVfxContainer"),
            ["player"] = _world.GetNode<Node2D>("AllyContainer"),
            ["enemies"] = _world.GetNode<Node2D>("EnemyContainer"),
            ["front"] = stage.GetNode<Node2D>("CombatVfxContainer"),
            ["ui"] = _ui,
            ["overlay"] = stage.GetNode<Node2D>("UiVfx"),
            ["guides"] = _guides
        };
        foreach (var name in new[] { "bars", "intents", "hand", "slots" })
        {
            _layers[name] = new Node2D { Name = name };
            _ui.AddChild(_layers[name]);
        }
        if (settings.Background.StartsWith('#'))
            Rect(_layers["background"], Center, new(4096, 2304), Color.FromString(settings.Background, Colors.Gray));
        else
            Sprite(_layers["background"], settings.Background, new(904, 552), new(2279, 1104));

        AddActor("player", settings.Player, _layers["player"], true);
        for (var i = 0; i < settings.Enemies.Length; i++)
            AddActor($"enemy{i}", settings.Enemies[i], _layers["enemies"], false);
        AddHud(settings, performScheme);
        _guides.Visible = settings.Guides;
        foreach (var layer in settings.Hide)
            _layers[layer].Hide();
    }

    public IEnumerable<(Vector2 Point, Vector2 Size)> EnemyTargets =>
        _sizes.Keys.Where(id => id != "player").Select(id => (Point(id), Size(id)));

    public NPerformArea? StudioPerformArea { get; private set; }
    public GodotObject? PlayerAnimationState { get; private set; }

    public Vector2 Size(string name) => _sizes.GetValueOrDefault(name.Split('.')[0]);
    public Node2D Layer(string name) => _layers[name];
    public Vector2 Point(string name) => _anchors.TryGetValue(name, out var point)
        ? point : throw new ArgumentException($"未知定位点 {name}");

    private void AddActor(string id, Actor actor, Node2D layer, bool player)
    {
        var root = new Node2D { Position = actor.Position, Scale = Vector2.One * actor.Scale };
        layer.AddChild(root);
        if (!player) _layers[id] = root;
        var topLeft = actor.HitboxOffset ?? new Vector2(-actor.Size.X / 2, -actor.Size.Y);
        var center = topLeft + actor.Size / 2;
        if (actor.Texture != null && ResourceLoader.Exists(actor.Texture))
        {
            var position = actor.TextureSize == null ? center : actor.VisualOffset;
            Sprite(root, actor.Texture, position, actor.TextureSize ?? actor.Size).FlipH = actor.FlipX;
        }
        else if (actor.Texture != null || actor.Skeleton == null || !ClassDB.CanInstantiate("SpineSprite") ||
                 !ResourceLoader.Exists(actor.Skeleton))
        {
            GD.PushWarning($"[studio] {id} 缺少模型或 Spine 扩展，使用命中框占位");
            Rect(root, center, actor.Size, new Color("717a97a0"));
        }
        else
        {
            var spine = (Node2D)ClassDB.Instantiate("SpineSprite").AsGodotObject();
            spine.Position = actor.VisualOffset;
            spine.Scale = new Vector2(actor.FlipX ? -1 : 1, 1) * actor.VisualScale;
            spine.Set("skeleton_data_res", GD.Load<Resource>(actor.Skeleton) ??
                throw new ArgumentException($"无法加载 {actor.Skeleton}"));
            root.AddChild(spine);
            var animationState = spine.Call("get_animation_state").AsGodotObject();
            animationState.Call("set_animation", actor.Animation, true);
            if (player) PlayerAnimationState = animationState;
        }

        // UI 和特效共享世界坐标，隐藏模型时依然可以检查落点。
        _anchors[id] = root.ToGlobal(actor.Spawn);
        _anchors[id + ".center"] = root.ToGlobal(center);
        _anchors[id + ".head"] = root.ToGlobal(new(center.X, topLeft.Y));
        _anchors[id + ".ground"] = root.GlobalPosition;
        var bounds = actor.Size * root.GlobalScale;
        // 战斗脚本按 Hitbox.Size 适配形状，镜头缩放只改变世界落点和屏幕上的辅助框。
        _sizes[id] = actor.Size;
        Outline(_guides, Point(id + ".center"), bounds, new Color("74d9ce"));
        var point = Point(id);
        Rect(_guides, point, new(26, 2), Colors.Yellow);
        Rect(_guides, point, new(2, 26), Colors.Yellow);
        Caption(_guides, id, point + new Vector2(0, -24), 18);
        var bar = root.GlobalPosition + new Vector2(0, 40);
        Rect(_layers["bars"], bar, new(196, 23), new Color("291b24"));
        Rect(_layers["bars"], bar, new(190, 17), new Color("b4313d"));
        Caption(_layers["bars"], player ? "80/80" : "42/42", bar, 20);
        if (!player)
        {
            var intent = root.ToGlobal(actor.Intent);
            Sprite(_layers["intents"], "res://images/packed/intents/attack/intent_attack_2.png", intent, new(60, 60));
            Caption(_layers["intents"], "12", intent + new Vector2(24, 16), 26);
        }
        GD.Print($"[studio] {id} spawn={point} bounds={bounds}");
    }

    private void AddHud(StageSettings settings, IPerformScheme? scheme)
    {
        const string combat = "res://images/packed/combat_ui/";
        Sprite(_ui, "res://images/packed/common_ui/card/energy_ironclad.png", new(104, 828), new(124, 124));
        Caption(_ui, "3/3", new(104, 828), 30);
        Sprite(_ui, combat + "draw_pile.png", new(103, 973), new(120, 120));
        Sprite(_ui, combat + "discard_pile.png", new(1817, 973), new(120, 120));
        Sprite(_ui, combat + "end_turn_button.png", new(1790, 819), new(255, 102));
        Caption(_ui, "End Turn", new(1790, 819), 24);
        for (int i = -2; i <= 2; i++)
        {
            var pos = new Vector2(960 + i * 152, 1034 + i * i * 10);
            Sprite(_layers["hand"], "res://images/events/crystal_sphere/crystal_sphere_card_back.png", pos,
                new(196, 270)).Rotation = i * 0.097f;
        }
        if (scheme != null)
        {
            AddRealPerformArea(scheme, settings);
            return;
        }

        for (var i = 0; i < 4; i++)
        {
            var slot = new Vector2(679 + 187 * i, 161);
            _anchors[$"slot{i}"] = slot;
            Rect(_layers["slots"], slot, new(160, 50), new Color("152036b0"));
            Outline(_layers["slots"], slot, new(160, 50), new Color("ead9b4b5"));
            Caption(_layers["slots"], "CDFG"[i].ToString(), slot, 22);
        }
    }

    private void AddRealPerformArea(IPerformScheme scheme, StageSettings settings)
    {
        var area = NPerformArea.Create(null);
        StudioPerformArea = area;
        area.Name = "StudioPerformArea";
        area.Position = Point("player.center");
        area.MouseFilter = Control.MouseFilterEnum.Ignore;
        var size = settings.Player.Size * settings.Player.Scale * settings.Zoom;
        area.SubmitScheme(scheme);
        area.ConfigureStudioPreview(new Rect2(-size * 0.5f, size));
        var slots = scheme.Groups.SelectMany(group => Enumerable.Range(group.BaseSlotIndex,
            Math.Clamp(settings.PlaylistRows ?? group.DefaultSlots, 1, group.MaxSlots))).ToArray();
        area.SyncSlots(scheme.TotalSlotCount, slots);
        _layers["slots"].AddChild(area);
        foreach (var (index, card) in settings.Playlist)
        {
            var portrait = card.Portrait != null && ResourceLoader.Exists(card.Portrait)
                ? GD.Load<Texture2D>(card.Portrait) : null;
            area.GetStudioSlot(index).SetStudioCard(card.Title, portrait);
        }
        for (var i = 0; i < scheme.Groups.Count; i++)
            _anchors[$"slot{i}"] = area.GetStudioSlot(scheme.Groups[i].BaseSlotIndex).GetSlotGlobalCenter();
        GD.Print($"[studio] {area.Name} center={area.Position} slots=[{string.Join(",", slots)}]");
    }

    private static Sprite2D Sprite(Node parent, string path, Vector2 point, Vector2 size)
    {
        var texture = GD.Load<Texture2D>(path) ?? throw new ArgumentException($"无法加载 {path}");
        var sprite = new Sprite2D { Texture = texture, Position = point, Scale = size / texture.GetSize() };
        parent.AddChild(sprite);
        return sprite;
    }

    private static void Rect(Node parent, Vector2 center, Vector2 size, Color color) =>
        parent.AddChild(new ColorRect { Position = center - size / 2, Size = size, Color = color,
            MouseFilter = Control.MouseFilterEnum.Ignore });

    private static void Outline(Node parent, Vector2 center, Vector2 size, Color color)
    {
        var half = size / 2;
        Vector2 corner = new(half.X, -half.Y);
        parent.AddChild(new Line2D { Position = center, Width = 2, DefaultColor = color, Closed = true,
            Points = [-half, corner, half, -corner] });
    }

    private static void Caption(Node parent, string text, Vector2 center, int size)
    {
        var label = new Label { Text = text, Position = center - new Vector2(90, 25), Size = new(180, 50),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeConstantOverride("outline_size", 6);
        parent.AddChild(label);
    }
}
#endif
