using System.Security.Cryptography;
using System.Text.Json;
using Filmaker.Core.Json;
using Filmaker.Core.Studio;

namespace Filmaker.Core.Scripts;

/// <summary>One spoken word with its time in the audio file, in milliseconds.</summary>
public sealed record SpokenWord(string Text, int StartMs, int EndMs);

/// <summary>
/// Word timings reported by the speech service, stored next to the audio as <c>{scene}-{n}.words.json</c>.
/// <see cref="AudioSha256"/> ties them to one exact audio file: replacing or re-recording the audio
/// invalidates them, and the timeline then falls back to estimated caption timing.
/// </summary>
public sealed record VoiceWordTimings
{
    public const int CurrentVersion = 1;

    public required int Version { get; init; }
    public required string Voice { get; init; }
    public required string Rate { get; init; }
    public required string AudioSha256 { get; init; }
    public required IReadOnlyList<SpokenWord> Words { get; init; }
}

public static class VoiceWords
{
    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Words file that belongs to an audio file (same folder and stem).</summary>
    public static string WordsPathFor(string audioPath)
    {
        var slash = audioPath.LastIndexOfAny(['/', '\\']);
        var dot = audioPath.LastIndexOf('.');
        var stem = dot > slash ? audioPath[..dot] : audioPath;
        return stem + ".words.json";
    }

    public static string Serialize(VoiceWordTimings timings) => StudioJson.Serialize(timings);

    /// <summary>Reads and sanity-checks a words file; <c>null</c> when it is missing, unreadable or malformed.</summary>
    public static VoiceWordTimings? Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var timings = JsonSerializer.Deserialize<VoiceWordTimings>(File.ReadAllText(path), StudioJson.Options);
            return timings is { Version: VoiceWordTimings.CurrentVersion, Words: not null } && IsOrdered(timings.Words) ? timings : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Words for <paramref name="audioPath"/> when its words file exists and was made from exactly this audio.</summary>
    public static VoiceWordTimings? ReadMatching(string audioPath)
    {
        if (Read(WordsPathFor(audioPath)) is not { } timings)
        {
            return null;
        }

        try
        {
            return File.Exists(audioPath) && string.Equals(HashFile(audioPath), timings.AudioSha256, StringComparison.OrdinalIgnoreCase)
                ? timings
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Words for a voice file given relative to the story folder (as stored in the timeline).</summary>
    public static VoiceWordTimings? ReadMatching(string storyDirectory, string relativeAudioPath) =>
        ReadMatching(AssetConventions.ToFullPath(storyDirectory, relativeAudioPath));

    internal static bool IsOrdered(IReadOnlyList<SpokenWord> words)
    {
        var previousStart = 0;
        foreach (var word in words)
        {
            if (word is null || string.IsNullOrWhiteSpace(word.Text) || word.StartMs < previousStart || word.EndMs < word.StartMs)
            {
                return false;
            }

            previousStart = word.StartMs;
        }

        return true;
    }
}
