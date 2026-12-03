using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Filmaker.Core.Studio;

/// <summary>Conventions for where user-supplied and generated media live next to a story.json.</summary>
public static class AssetConventions
{
    public static readonly string[] VideoExtensions = [".mp4", ".mov", ".webm", ".mkv"];
    public static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp"];
    public static readonly string[] AudioExtensions = [".wav", ".mp3", ".m4a", ".aac", ".ogg", ".flac"];

    public const string ClipsFolder = "assets/clips";
    public const string ImagesFolder = "assets/images";
    public const string PlaceholdersFolder = "assets/placeholders";
    public const string CompositesFolder = "assets/composites";
    public const string LayeredGeneratedFolder = "assets/layered-generated";
    public const string LayeredMediaFolder = "assets/layered";
    public const string VoiceFolder = "assets/voice";
    public const string FontsFolder = "assets/fonts";
    public const string SfxFolder = "assets/sfx";
    public const string MusicFolder = "assets/music";

    public static string ImageFile(string sceneId) => $"{ImagesFolder}/{sceneId}.png";

    public static string VoiceFile(string sceneId, int lineNumber) => $"{VoiceFolder}/{sceneId}-{lineNumber}.wav";

    /// <summary>Text-to-speech output for a dialogue line; a recorded file with a higher-priority extension wins.</summary>
    public static string GeneratedVoiceFile(string sceneId, int lineNumber) => $"{VoiceFolder}/{sceneId}-{lineNumber}.mp3";

    public static string VoiceSubtitleFile(string sceneId, int lineNumber) => $"{VoiceFolder}/{sceneId}-{lineNumber}.srt";

    /// <summary>Per-word timings of a generated voice line (see <c>VoiceWords</c>).</summary>
    public static string VoiceWordsFile(string sceneId, int lineNumber) => $"{VoiceFolder}/{sceneId}-{lineNumber}.words.json";

    /// <summary>Finds <c>{folder}/{baseName}.{ext}</c> (case-insensitive) honouring the extension priority.</summary>
    public static string? Find(string storyDirectory, string relativeFolder, string baseName, IReadOnlyList<string> extensions)
    {
        var directory = Path.Combine(storyDirectory, relativeFolder.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var candidates = Directory.EnumerateFiles(directory)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => string.Equals(Path.GetFileNameWithoutExtension(name), baseName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var extension in extensions)
        {
            var match = candidates.FirstOrDefault(name => string.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return $"{relativeFolder}/{match}";
            }
        }

        return null;
    }

    public static string ToFullPath(string directory, string relativePath) =>
        Path.GetFullPath(Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    public static bool IsSafeRelativePath(string path) =>
        path.Length <= 260 && Regex.IsMatch(path,
            @"^(?:[A-Za-z0-9_-][A-Za-z0-9_.-]*/)*[A-Za-z0-9_-][A-Za-z0-9_.-]*$",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Makes a file name that satisfies the schema's relativePath pattern (ASCII, no spaces).</summary>
    public static string SafeFileName(string fileName, string fallbackStem)
    {
        var extension = SafeSegment(Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant());
        var stem = SafeSegment(Path.GetFileNameWithoutExtension(fileName));
        if (stem.Length == 0)
        {
            stem = fallbackStem;
        }

        return extension.Length == 0 ? stem : $"{stem}.{extension}";
    }

    private static string SafeSegment(string value)
    {
        var decomposed = value.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')
            {
                builder.Append(ch);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.ToString().Trim('-');
    }
}
