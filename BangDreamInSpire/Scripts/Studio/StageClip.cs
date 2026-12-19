#if TOOLS
using System.Security.Cryptography;
using System.Text.Json;
using Godot;

namespace BangDreamInSpire.Scripts.Studio;

public sealed record ClipSettings
{
    public sealed record SourceFile(string Path, string Sha256);
    public sealed record Point(int X, int Y);
    public sealed record Size(int Width, int Height);
    public sealed record Rect(int X, int Y, int Width, int Height);
    public sealed record Frame(string File, Rect? Rect, bool Empty, bool Rotated, Rect? Trim, Size? Size, Point? Pivot);

    public required JsonElement Source { get; init; }
    public required SourceFile[] Files { get; init; }
    public required Dictionary<string, Frame> Frames { get; init; }
    public string? Sequence { get; init; }
    public required string[] Order { get; init; }
    public required double[] Durations { get; init; }
    public bool Loop { get; init; }
    public Point? Pivot { get; init; }

    public Func<CanvasItem> Prepare()
    {
        if (Order.Length == 0 || (Sequence == null ? Order.Length != 1 : Order.Length != Durations.Length))
            throw new JsonException("素材帧序或时长无效");
        var files = new Dictionary<string, Image>();
        try
        {
            foreach (var file in Files)
                files.Add(file.Path, LoadImage(file));
            var slots = Frames.ToDictionary(pair => pair.Key, pair => Render(pair.Value, files[pair.Value.File]));
            var playback = Order.Select(key => slots[key]).ToArray();
            GD.Print($"[studio] {JsonSerializer.Serialize(Source)} sequence={Sequence} slots={Frames.Count} frames={Order.Length} " +
                     $"empty={playback.Count(frame => frame.Empty)} loop={Loop} ms={Durations.Sum():F3}");
            if (Sequence == null)
            {
                var frame = playback[0];
                return () => new Sprite2D { Texture = frame.Texture, Centered = false, Offset = frame.Offset,
                    Visible = !frame.Empty };
            }

            if (Durations.Any(duration => !double.IsFinite(duration) || duration < 1))
                throw new JsonException("逐帧时长须至少为 1 ms");
            return () => new StageClip { Frames = playback, Durations = Durations, Loop = Loop };
        }
        finally
        {
            foreach (var image in files.Values) image.Dispose();
        }
    }

    private static Image LoadImage(SourceFile file)
    {
        var root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://../.scratch/vfx"));
        var path = Path.GetFullPath(file.Path, root);
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException($"素材路径越界 {file.Path}");
        var bytes = Godot.FileAccess.GetFileAsBytes(path);
        if (bytes.Length == 0)
            throw new InvalidDataException($"无法读取素材 {file.Path}");
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"素材 SHA-256 不符 {file.Path}");
        var image = new Image();
        var result = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => image.LoadPngFromBuffer(bytes),
            ".webp" => image.LoadWebpFromBuffer(bytes),
            ".jpg" or ".jpeg" => image.LoadJpgFromBuffer(bytes),
            _ => Error.FileUnrecognized
        };
        if (result == Error.Ok) return image;
        image.Dispose();
        throw new InvalidDataException($"无法解码 {file.Path} ({result})");
    }

    private ClipFrame Render(Frame frame, Image image)
    {
        var area = frame.Rect is { } r ? new Rect2I(r.X, r.Y, r.Width, r.Height)
            : new Rect2I(Vector2I.Zero, image.GetSize());
        if (!area.HasArea() || !new Rect2I(Vector2I.Zero, image.GetSize()).Encloses(area))
            throw new InvalidDataException($"帧区域越界 {area} / {frame.File}");
        using var pixels = image.GetRegion(area);
        if (frame.Rotated) pixels.Rotate90(ClockDirection.Clockwise);
        var content = pixels.GetSize();
        var size = frame.Size is { } s ? new Vector2I(s.Width, s.Height) : content;
        var trim = frame.Trim ?? new Rect(0, 0, content.X, content.Y);
        var pivot = frame.Pivot ?? Pivot;
        Vector2 origin = pivot == null ? (Vector2)size / 2 : new(pivot.X, pivot.Y);
        if (trim.Width != content.X || trim.Height != content.Y || trim.X < 0 || trim.Y < 0 ||
            trim.X > size.X - content.X || trim.Y > size.Y - content.Y ||
            origin.X < 0 || origin.Y < 0 || origin.X > size.X || origin.Y > size.Y)
            throw new InvalidDataException($"裁边或轴心超出原始画布 {frame.File}");
        return new ClipFrame(ImageTexture.CreateFromImage(pixels), new Vector2(trim.X, trim.Y) - origin, frame.Empty);
    }
}

internal sealed record ClipFrame(Texture2D Texture, Vector2 Offset, bool Empty);

internal sealed partial class StageClip : Sprite2D
{
    internal ClipFrame[] Frames { get; init; } = [];
    internal double[] Durations { get; init; } = [];
    internal bool Loop { get; init; }

    private int _frame;
    private double _elapsed;

    public override void _Ready()
    {
        Centered = false;
        DisplayFrame();
    }

    public override void _Process(double delta)
    {
        // 首张截图对应零时刻。保持毫秒余量，避免非整数帧率在循环中漂移。
        while (_elapsed + 0.000001 >= Durations[_frame])
        {
            _elapsed -= Durations[_frame];
            _frame++;
            if (_frame == Frames.Length)
            {
                if (!Loop)
                {
                    QueueFree();
                    return;
                }
                _frame = 0;
            }
            DisplayFrame();
        }
        _elapsed += delta * 1000;
    }

    private void DisplayFrame()
    {
        var frame = Frames[_frame];
        Texture = frame.Texture;
        Offset = frame.Offset;
        Visible = !frame.Empty;
    }
}
#endif
