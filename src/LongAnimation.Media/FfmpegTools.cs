using System.Runtime.InteropServices;

namespace LongAnimation.Media;

public sealed class FfmpegNotFoundException(string message) : Exception(message);

/// <summary>Locations of the ffmpeg/ffprobe executables.</summary>
public sealed record FfmpegTools(string FfmpegPath, string FfprobePath)
{
    public const string EnvironmentVariable = "LONGANIMATION_FFMPEG";

    private static readonly string FfmpegName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "ffmpeg.exe" : "ffmpeg";
    private static readonly string FfprobeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "ffprobe.exe" : "ffprobe";

    public static FfmpegTools Locate() =>
        TryLocate() ?? throw new FfmpegNotFoundException(
            $"Không tìm thấy ffmpeg/ffprobe. Cài bằng 'winget install Gyan.FFmpeg' hoặc đặt biến môi trường {EnvironmentVariable} trỏ tới thư mục chứa ffmpeg.");

    /// <summary>
    /// Looks in <c>LONGANIMATION_FFMPEG</c>, the process PATH, the persisted user/machine PATH (a fresh winget
    /// install is not visible to already running processes) and finally the winget package folder.
    /// </summary>
    public static FfmpegTools? TryLocate()
    {
        foreach (var directory in CandidateDirectories())
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            try
            {
                var ffmpeg = Path.Combine(directory, FfmpegName);
                var ffprobe = Path.Combine(directory, FfprobeName);
                if (File.Exists(ffmpeg) && File.Exists(ffprobe))
                {
                    return new FfmpegTools(Path.GetFullPath(ffmpeg), Path.GetFullPath(ffprobe));
                }
            }
            catch (ArgumentException)
            {
                // Malformed PATH entry.
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidateDirectories()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var trimmed = configured.Trim().Trim('"');
            if (File.Exists(trimmed))
            {
                yield return Path.GetDirectoryName(Path.GetFullPath(trimmed))!;
            }
            else
            {
                yield return trimmed;
                yield return Path.Combine(trimmed, "bin");
            }
        }

        foreach (var directory in SplitPath(Environment.GetEnvironmentVariable("PATH")))
        {
            yield return directory;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            yield break;
        }

        foreach (var target in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            foreach (var directory in SplitPath(Environment.GetEnvironmentVariable("PATH", target)))
            {
                yield return Environment.ExpandEnvironmentVariables(directory);
            }
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(localAppData))
        {
            yield break;
        }

        yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Links");
        var packages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (!Directory.Exists(packages))
        {
            yield break;
        }

        var builds = Directory.EnumerateDirectories(packages, "Gyan.FFmpeg*")
            .SelectMany(package => Directory.EnumerateDirectories(package))
            .Select(build => Path.Combine(build, "bin"))
            .Where(Directory.Exists)
            .OrderByDescending(Directory.GetLastWriteTimeUtc)
            .ToList();
        foreach (var bin in builds)
        {
            yield return bin;
        }
    }

    private static IEnumerable<string> SplitPath(string? value) =>
        string.IsNullOrEmpty(value)
            ? []
            : value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p.Trim('"'));
}
