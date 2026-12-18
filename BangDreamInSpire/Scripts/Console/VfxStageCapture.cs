using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace BangDreamInSpire.Scripts.Console;

internal static class VfxStageCapture
{
    public static CmdResult Capture(Player? player)
    {
        var room = NCombatRoom.Instance;
        if (player == null || room?.GetCreatureNode(player.Creature) is not { } source)
            return new CmdResult(false, "请在战斗中采集布局");

        var scene = room.SceneContainer;
        var center = new Vector2(960, 540);
        var layout = new
        {
            player = Describe(source, scene),
            enemies = room.CreatureNodes.Where(n => n.Entity.IsEnemy && n.Entity.IsAlive)
                .Select(n => Describe(n, scene)).ToArray(),
            zoom = scene.GetGlobalTransform().Scale.X,
            offset = Pair(scene.GetGlobalTransform() * center - center),
            viewport = Pair(room.GetViewportRect().Size),
            hdr = room.GetViewport().UseHdr2D,
            background = room.Background?.SceneFilePath
        };
        var json = JsonSerializer.Serialize(layout);
        GD.Print($"[studio-layout] {json}");
        return new CmdResult(true, json);
    }

    private static object Describe(NCreature node, Control scene)
    {
        var body = node.Visuals.GetCurrentBody();
        var toScene = scene.GetGlobalTransform().AffineInverse();
        var origin = toScene * node.GlobalPosition;
        var scale = node.GetGlobalTransform().Scale.X / scene.GetGlobalTransform().Scale.X;
        var skeleton = body.GetClass() == "SpineSprite"
            ? (body.Get("skeleton_data_res").AsGodotObject() as Resource)?.ResourcePath : null;
        return new
        {
            position = Pair(origin),
            spawn = Pair((toScene * node.VfxSpawnPosition - origin) / scale),
            intent = Pair((toScene * node.Visuals.IntentPosition.GlobalPosition - origin) / scale),
            size = Pair(node.Hitbox.Size),
            hitbox_offset = Pair((toScene * node.Hitbox.GlobalPosition - origin) / scale),
            scale,
            skeleton,
            texture = (body as Sprite2D)?.Texture?.ResourcePath,
            texture_size = body is Sprite2D sprite && sprite.Texture != null
                ? Pair(sprite.GetRect().Size * body.GlobalScale.Abs() / scene.GetGlobalTransform().Scale.X / scale)
                : null,
            flip_x = (body.GetGlobalTransform().X.X < 0) ^ (body is Sprite2D { FlipH: true }),
            visual_offset = Pair((toScene * body.GlobalPosition - origin) / scale),
            visual_scale = Mathf.Abs(body.GlobalScale.Y / node.GetGlobalTransform().Scale.Y)
        };
    }

    private static float[] Pair(Vector2 point) => [point.X, point.Y];
}
