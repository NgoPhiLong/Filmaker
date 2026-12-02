using System.Collections.Concurrent;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Tests.TestSupport;

/// <summary>Probe that never starts ffprobe; records every probed path (full path).</summary>
public sealed class FakeMediaProbe : IMediaProbe
{
    private readonly ConcurrentQueue<string> _probed = new();

    /// <summary>Per file name (e.g. <c>s01-1.wav</c>) results that replace the defaults.</summary>
    public Dictionary<string, MediaInfo> Overrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int DefaultAudioMs { get; set; } = 1500;

    public Func<string, bool>? FailWhen { get; set; }

    public IReadOnlyList<string> ProbedPaths => _probed.ToArray();

    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        _probed.Enqueue(Path.GetFullPath(path));
        if (FailWhen?.Invoke(path) == true)
        {
            throw new MediaProbeException("fake probe failure: " + path);
        }

        if (Overrides.TryGetValue(Path.GetFileName(path), out var info))
        {
            return Task.FromResult(info);
        }

        var result = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".webp" => new MediaInfo(null, 1080, 1920, true, false),
            ".mp4" or ".mov" or ".webm" or ".mkv" => new MediaInfo(10_000, 1080, 1920, true, false),
            _ => new MediaInfo(DefaultAudioMs, null, null, false, true),
        };
        return Task.FromResult(result);
    }
}

/// <summary>Placeholder generator that writes a dummy file and records each request.</summary>
public sealed class FakePlaceholderGenerator : IPlaceholderImageGenerator
{
    private readonly ConcurrentQueue<(PlaceholderCard Card, string Path)> _calls = new();

    public bool Fail { get; set; }

    public IReadOnlyList<(PlaceholderCard Card, string Path)> Calls => _calls.ToArray();

    public Task GenerateAsync(PlaceholderCard card, string outputPath, CancellationToken cancellationToken)
    {
        var full = Path.GetFullPath(outputPath);
        _calls.Enqueue((card, full));
        if (Fail)
        {
            throw new IOException("fake placeholder failure");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, [0x89, (byte)'P', (byte)'N', (byte)'G']);
        return Task.CompletedTask;
    }
}
