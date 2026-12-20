#if TOOLS
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace BangDreamInSpire.Scripts.Studio;

internal sealed record Actor
{
    public Vector2 Position { get; init; } = new(1536, 727);
    public Vector2 Spawn { get; init; } = new(0, -72);
    public Vector2 Intent { get; init; } = new(0, -180);
    public Vector2 Size { get; init; } = new(270, 146);
    public Vector2? HitboxOffset { get; init; }
    public bool FlipX { get; init; }
    public float Scale { get; init; } = 1;
    public Vector2? TextureSize { get; init; }
    public string? Texture { get; init; }
    public string? Skeleton { get; init; } = "res://animations/monsters/nibbit/nibbit_skel_data.tres";
    public string Animation { get; init; } = "idle_loop";
    public float VisualScale { get; init; } = 0.28f;
    public Vector2 VisualOffset { get; init; } = new(-16, -17);
}

public sealed record Cue
{
    public double At { get; init; }
    public string? Effect { get; init; }
    public ClipSettings? Clip { get; init; }
    public float Scale { get; init; } = 1;
    public string? OnHit { get; init; }
    public string From { get; init; } = "player";
    public string Target { get; init; } = "enemy0";
    public string Layer { get; init; } = "front";
    public Dictionary<string, JsonElement> Set { get; init; } = [];
    public string[] Hide { get; init; } = [];
    public float Charge { get; init; } = 0.15f;
    public int Index { get; init; }
    public int Hits { get; init; } = 1;
    public int? Echoes { get; init; }
}

internal sealed record PlaylistCard(string Title, string? Portrait);

internal sealed record StageSettings
{
    public string Background { get; init; } = "res://images/rooms/overgrowth/overgrowth_00.png";
    public Vector2 Offset { get; init; }
    public float Zoom { get; init; } = 1;
    public bool Guides { get; init; }
    public bool Loop { get; init; } = true;
    public int FixedFps { get; init; }
    public int? PlaylistRows { get; init; }
    public Dictionary<int, PlaylistCard> Playlist { get; init; } = [];
    public double Duration { get; init; } = 2.5;
    public double Speed { get; init; } = 1;
    public string[] Hide { get; init; } = [];
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public Actor Player { get; init; } = new()
    {
        Position = new(408, 734), Spawn = new(4, -168), Size = new(242, 278),
        Skeleton = "res://animations/characters/ironclad/ironclad_skel_data.tres", VisualOffset = new(5, -19)
    };
    public Actor[] Enemies { get; init; } = [new()];
    public Cue[] Timeline { get; init; } = [];

    public static StageSettings Read(string? defaultPath = null)
    {
        var path = OS.GetCmdlineUserArgs().FirstOrDefault()
                   ?? defaultPath ?? "res://Studio/standard.json";
        var json = Godot.FileAccess.GetFileAsString(path);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new PointConverter() }
        };
        var settings = JsonSerializer.Deserialize<StageSettings>(json, options) ?? throw new JsonException(path);
        if (!double.IsFinite(settings.Speed + settings.Duration) || !float.IsFinite(settings.Zoom) ||
            settings.Speed <= 0 || settings.Zoom <= 0 || settings.Duration <= 0 ||
            settings.Timeline.Length == 0 || settings.Timeline.Any(c => c.At < 0 || c.At >= settings.Duration))
            throw new JsonException("速度、缩放、时长须为正数，时间轴至少有一个事件且均位于播放区间内");
        foreach (var cue in settings.Timeline)
        {
            if ((cue.Effect == null) == (cue.Clip == null) || cue.Scale <= 0)
                throw new JsonException("事件需要一个特效或素材，缩放须为正数");
            if (cue.Clip != null && (cue.OnHit != null || cue.Set.Count > 0 || cue.Hide.Length > 0))
                throw new JsonException("原图和序列仅支持定位、分层和缩放");
        }
        foreach (var actor in settings.Enemies.Append(settings.Player))
            if (actor.Size.X <= 0 || actor.Size.Y <= 0 || actor.Scale <= 0)
                throw new JsonException("角色尺寸与缩放须为正数");
        return settings;
    }

    private sealed class PointConverter : JsonConverter<Vector2>
    {
        public override Vector2 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var values = JsonSerializer.Deserialize<float[]>(ref reader);
            return values is [var x, var y] ? new(x, y) : throw new JsonException("需要 [x,y]");
        }

        public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new[] { value.X, value.Y });
    }
}
#endif
