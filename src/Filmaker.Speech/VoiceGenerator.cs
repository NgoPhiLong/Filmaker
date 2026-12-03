using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Filmaker.Core.Json;
using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Core.Studio;

namespace Filmaker.Speech;

public enum VoiceLineState
{
    /// <summary>No voice file yet.</summary>
    Missing,

    /// <summary>Generated earlier, but the text, voice or speed changed since.</summary>
    Stale,

    /// <summary>Generated and still matching the script.</summary>
    UpToDate,

    /// <summary>A file supplied by the user; never replaced automatically.</summary>
    Recorded,

    Generated,
    Failed,
}

public sealed record VoiceLineResult(VoiceLine Line, VoiceLineState State, string? Message = null);

public sealed record VoiceProgress(int Index, int Total, VoiceLineResult Result);

public sealed record VoiceGenerationResult(IReadOnlyList<VoiceLineResult> Lines)
{
    public int Count(VoiceLineState state) => Lines.Count(line => line.State == state);

    public bool HasFailures => Lines.Any(line => line.State == VoiceLineState.Failed);
}

/// <summary>
/// Turns the dialogue of a story into <c>assets/voice/{scene}-{n}.mp3</c> plus a per-line <c>.srt</c> and, when the
/// synthesizer reports them, the spoken words with their times (<c>.words.json</c>, used to time captions).
/// A manifest remembers what was generated, so edited lines are redone and recorded files are left alone.
/// </summary>
public sealed class VoiceGenerator(ISpeechSynthesizer synthesizer)
{
    public const string ManifestFile = AssetConventions.VoiceFolder + "/voice-manifest.json";

    private static readonly JsonSerializerOptions ManifestJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static IReadOnlyList<VoiceLineResult> Inspect(Story story, string storyDirectory)
    {
        var manifest = LoadManifest(storyDirectory);
        return VoiceScript.Lines(story).Select(line => Inspect(line, story, storyDirectory, manifest)).ToArray();
    }

    /// <param name="overwrite">Also regenerate lines that are up to date. Files the user supplied are never replaced.</param>
    public async Task<VoiceGenerationResult> GenerateAsync(
        Story story,
        string storyDirectory,
        bool overwrite,
        IProgress<VoiceProgress>? progress,
        CancellationToken cancellationToken)
    {
        var manifest = LoadManifest(storyDirectory);
        var lines = VoiceScript.Lines(story);
        var results = new List<VoiceLineResult>(lines.Count);
        for (var index = 0; index < lines.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = lines[index];
            var result = Inspect(line, story, storyDirectory, manifest);
            var wordsOnly = result.State is VoiceLineState.UpToDate && !overwrite && synthesizer.SupportsWordTimings
                && VoiceWords.ReadMatching(AssetConventions.ToFullPath(storyDirectory, line.AudioFile)) is null;
            var replaceable = wordsOnly
                || result.State is VoiceLineState.Missing or VoiceLineState.Stale
                || (overwrite && result.State is VoiceLineState.UpToDate);
            if (replaceable)
            {
                // A line made before word timings existed is redone so captions can follow the words; if that fails,
                // the existing audio is still correct and the line stays up to date.
                var generated = await GenerateLineAsync(line, storyDirectory, manifest, cancellationToken).ConfigureAwait(false);
                result = wordsOnly && generated.State is VoiceLineState.Failed
                    ? result with { Message = $"Chưa lấy được mốc thời gian từng từ: {generated.Message}" }
                    : generated;
            }

            results.Add(result);
            progress?.Report(new VoiceProgress(index + 1, lines.Count, result));
        }

        return new VoiceGenerationResult(results);
    }

    private async Task<VoiceLineResult> GenerateLineAsync(VoiceLine line, string storyDirectory, Dictionary<string, string> manifest, CancellationToken cancellationToken)
    {
        if (line.Voice is null)
        {
            return new VoiceLineResult(line, VoiceLineState.Failed, "Chưa chọn giọng cho người nói này.");
        }

        SpeechResult speech;
        try
        {
            speech = await synthesizer.SynthesizeAsync(
                new SpeechRequest(line.Text, line.Voice, line.Rate),
                AssetConventions.ToFullPath(storyDirectory, line.AudioFile),
                AssetConventions.ToFullPath(storyDirectory, line.SubtitleFile),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is EdgeTtsException or IOException or UnauthorizedAccessException)
        {
            return new VoiceLineResult(line, VoiceLineState.Failed, ex.Message);
        }

        manifest[line.Key] = Fingerprint(line);
        SaveManifest(storyDirectory, manifest);
        return new VoiceLineResult(line, VoiceLineState.Generated, SaveWords(line, storyDirectory, speech.Words));
    }

    /// <summary>Records the word times next to the new audio, or removes outdated ones. Returns a warning on failure.</summary>
    private static string? SaveWords(VoiceLine line, string storyDirectory, IReadOnlyList<SpokenWord>? words)
    {
        var path = AssetConventions.ToFullPath(storyDirectory, line.WordsFile);
        try
        {
            if (words is null)
            {
                File.Delete(path);
                return null;
            }

            StudioJson.WriteFile(path, new VoiceWordTimings
            {
                Version = VoiceWordTimings.CurrentVersion,
                Voice = line.Voice!,
                Rate = line.Rate,
                AudioSha256 = VoiceWords.HashFile(AssetConventions.ToFullPath(storyDirectory, line.AudioFile)),
                Words = words,
            });
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Không ghi được mốc thời gian từng từ: {ex.Message}";
        }
    }

    private static VoiceLineResult Inspect(VoiceLine line, Story story, string storyDirectory, Dictionary<string, string> manifest)
    {
        var existing = AssetConventions.Find(storyDirectory, AssetConventions.VoiceFolder, line.Key, AssetConventions.AudioExtensions);
        if (existing is null)
        {
            var scene = story.Scenes.First(item => item.Id == line.SceneId);
            var sceneFile = scene.Dialogue.Count == 1
                ? AssetConventions.Find(storyDirectory, AssetConventions.VoiceFolder, line.SceneId, AssetConventions.AudioExtensions)
                : null;
            return sceneFile is null
                ? new VoiceLineResult(line, VoiceLineState.Missing)
                : new VoiceLineResult(line, VoiceLineState.Recorded, $"Đã có {sceneFile}.");
        }

        if (!string.Equals(existing, line.AudioFile, StringComparison.OrdinalIgnoreCase) || !manifest.TryGetValue(line.Key, out var fingerprint))
        {
            return new VoiceLineResult(line, VoiceLineState.Recorded, $"Đã có {existing}.");
        }

        return new VoiceLineResult(line, fingerprint == Fingerprint(line) ? VoiceLineState.UpToDate : VoiceLineState.Stale);
    }

    private static string Fingerprint(VoiceLine line) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{line.Voice}\n{line.Rate}\n{line.Text}")));

    private static Dictionary<string, string> LoadManifest(string storyDirectory)
    {
        var path = AssetConventions.ToFullPath(storyDirectory, ManifestFile);
        try
        {
            if (File.Exists(path)
                && JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), ManifestJson) is { Version: 1, Lines: { } lines })
            {
                return new Dictionary<string, string>(lines, StringComparer.Ordinal);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Unreadable manifest: existing files are then treated as recordings and never overwritten silently.
        }

        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private static void SaveManifest(string storyDirectory, Dictionary<string, string> manifest)
    {
        var path = AssetConventions.ToFullPath(storyDirectory, ManifestFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var ordered = new SortedDictionary<string, string>(manifest, StringComparer.Ordinal);
            File.WriteAllText(staging, JsonSerializer.Serialize(new Manifest(1, ordered), ManifestJson), new UTF8Encoding(false));
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    private sealed record Manifest(int Version, IDictionary<string, string>? Lines);
}
