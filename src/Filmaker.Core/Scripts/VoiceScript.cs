using System.Globalization;
using Filmaker.Core.Models;
using Filmaker.Core.Studio;

namespace Filmaker.Core.Scripts;

/// <summary>One dialogue line as a text-to-speech job. <paramref name="LineNumber"/> starts at 1 within its scene.</summary>
public sealed record VoiceLine(
    string SceneId,
    int LineNumber,
    string Speaker,
    string Text,
    string? Voice,
    string Rate)
{
    public string Key => $"{SceneId}-{LineNumber}";

    /// <summary>Paths relative to the story folder.</summary>
    public string AudioFile => AssetConventions.GeneratedVoiceFile(SceneId, LineNumber);

    public string SubtitleFile => AssetConventions.VoiceSubtitleFile(SceneId, LineNumber);

    public string WordsFile => AssetConventions.VoiceWordsFile(SceneId, LineNumber);
}

/// <summary>Extracts the spoken lines of a story and resolves which voice reads each of them.</summary>
public static class VoiceScript
{
    public static IReadOnlyList<VoiceLine> Lines(Story story)
    {
        var lines = new List<VoiceLine>();
        foreach (var scene in story.Scenes)
        {
            for (var index = 0; index < scene.Dialogue.Count; index++)
            {
                var line = scene.Dialogue[index];
                lines.Add(new VoiceLine(scene.Id, index + 1, line.Speaker, line.Text.Trim(),
                    ResolveVoice(story, line.Speaker), Rate(line.Speed)));
            }
        }

        return lines;
    }

    public static IReadOnlyList<string> Speakers(Story story) =>
        story.Scenes.SelectMany(scene => scene.Dialogue).Select(line => line.Speaker).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>Speaker entry, then the story default, then a built-in voice for the story language.</summary>
    public static string? ResolveVoice(Story story, string speaker)
    {
        if (story.Voice?.Speakers is { } speakers && speakers.TryGetValue(speaker, out var voice))
        {
            return voice;
        }

        return story.Voice?.Default ?? DefaultVoice(story.Language, speaker == Story.Narrator);
    }

    public static string? DefaultVoice(string language, bool narrator) =>
        language.Split('-')[0].ToLowerInvariant() switch
        {
            "vi" => narrator ? "vi-VN-HoaiMyNeural" : "vi-VN-NamMinhNeural",
            "en" => narrator ? "en-US-JennyNeural" : "en-US-GuyNeural",
            _ => null,
        };

    /// <summary>Speaking rate relative to normal speed, e.g. 1.2 → <c>+20%</c>.</summary>
    public static string Rate(double? speed)
    {
        var percent = (int)Math.Round(((speed ?? 1.0) - 1.0) * 100, MidpointRounding.AwayFromZero);
        percent = Math.Clamp(percent, -50, 100);
        return percent.ToString("+0;-0", CultureInfo.InvariantCulture) + "%";
    }
}
