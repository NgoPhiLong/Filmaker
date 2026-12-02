using LongAnimation.Core.Models;

namespace LongAnimation.Core.Timelines;

public sealed record MediaInfo(int? DurationMs, int? Width, int? Height, bool HasVideo, bool HasAudio);

/// <summary>Reads duration/dimensions of media files (implemented with ffprobe in LongAnimation.Media).</summary>
public interface IMediaProbe
{
    Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken);
}

public sealed class MediaProbeException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>Content of a temporary storyboard card shown until the real scene image exists.</summary>
public sealed record PlaceholderCard
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required string Background { get; init; }
    public required string AccentColor { get; init; }
    public required string InkColor { get; init; }
    public required string Heading { get; init; }
    public required string Subheading { get; init; }
    public required string Body { get; init; }
    public required IReadOnlyList<string> Details { get; init; }
    public required string Footer { get; init; }
    public required string TitleFontFamily { get; init; }
    public required string BodyFontFamily { get; init; }
    public required IReadOnlyList<string> FontFiles { get; init; }
}

public interface IPlaceholderImageGenerator
{
    Task GenerateAsync(PlaceholderCard card, string outputPath, CancellationToken cancellationToken);
}

public sealed record CompositeLayer(string ImagePath, StagePosition Position, bool IsFace);

public sealed record SceneComposition(
    int Width,
    int Height,
    string BackgroundColor,
    string? BackgroundPath,
    double FloorFraction,
    IReadOnlyList<CompositeLayer> Layers);

public interface ISceneImageComposer
{
    Task GenerateAsync(SceneComposition composition, string outputPath, CancellationToken cancellationToken);
}
