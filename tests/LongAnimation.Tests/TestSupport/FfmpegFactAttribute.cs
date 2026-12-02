using LongAnimation.Media;

namespace LongAnimation.Tests.TestSupport;

/// <summary>Fact that is skipped when ffmpeg/ffprobe cannot be located by <see cref="FfmpegTools.TryLocate"/>.</summary>
public sealed class FfmpegFactAttribute : FactAttribute
{
    private static readonly Lazy<FfmpegTools?> LocatedTools = new(FfmpegTools.TryLocate);

    public FfmpegFactAttribute() => Skip = SkipReason;

    public static FfmpegTools Tools => LocatedTools.Value ?? throw new InvalidOperationException("FFmpeg is not available.");

    internal static string? SkipReason => LocatedTools.Value is null
        ? $"FFmpeg/ffprobe not found (install Gyan.FFmpeg or set {FfmpegTools.EnvironmentVariable})."
        : null;
}

/// <summary>Theory counterpart of <see cref="FfmpegFactAttribute"/>.</summary>
public sealed class FfmpegTheoryAttribute : TheoryAttribute
{
    public FfmpegTheoryAttribute() => Skip = FfmpegFactAttribute.SkipReason;
}
