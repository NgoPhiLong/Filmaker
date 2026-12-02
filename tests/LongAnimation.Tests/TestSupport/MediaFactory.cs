using System.Globalization;
using LongAnimation.Media;

namespace LongAnimation.Tests.TestSupport;

/// <summary>
/// Creates small real media files from ffmpeg lavfi sources. Only for <see cref="FfmpegFactAttribute"/> tests.
/// </summary>
public static class MediaFactory
{
    public static Task<string> ImageAsync(string path, int width, int height, string color = "0x3A7BD5") =>
        WriteAsync(path, "-f", "lavfi", "-i", Invariant($"color=c={color}:s={width}x{height}:d=1"), "-frames:v", "1", "-update", "1");

    /// <summary>48 kHz mono sine (peak ≈ −18 dBFS, ≈ −21.7 LUFS).</summary>
    public static Task<string> ToneAsync(string path, double seconds, int frequency = 440) =>
        WriteAsync(path, "-f", "lavfi", "-i", Invariant($"sine=frequency={frequency}:sample_rate=48000:duration={seconds}"));

    /// <summary>Silent H.264 test-pattern clip.</summary>
    public static Task<string> ClipAsync(string path, int width, int height, double seconds, int fps = 30) =>
        WriteAsync(path, "-f", "lavfi", "-i", Invariant($"testsrc2=s={width}x{height}:r={fps}:d={seconds}"),
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p");

    /// <summary>Runs ffmpeg quietly (several outputs may be written by one call); throws when it fails.</summary>
    public static async Task RunAsync(params string[] arguments)
    {
        var result = await ProcessRunner.RunAsync(
            FfmpegFactAttribute.Tools.FfmpegPath,
            ["-hide_banner", "-nostdin", "-y", "-loglevel", "error", .. arguments],
            null,
            null,
            CancellationToken.None);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg {string.Join(' ', arguments)} failed:{Environment.NewLine}{result.ErrorTail()}");
        }
    }

    public static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private static async Task<string> WriteAsync(string path, params string[] arguments)
    {
        var output = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await RunAsync([.. arguments, output]);
        return output;
    }
}
