using System.Globalization;
using System.Text;
using Filmaker.Core.Models;

namespace Filmaker.Core.Scripts;

public sealed record SrtCue(int StartMs, int EndMs, string Text);

/// <summary>SubRip (.srt) subtitles.</summary>
public static class SrtWriter
{
    /// <summary>Captions of a timeline on the absolute video clock, so the file matches the rendered MP4.</summary>
    public static IReadOnlyList<SrtCue> FromTimeline(Timeline timeline) =>
        timeline.Scenes
            .SelectMany(scene => scene.Captions.Select(caption =>
                new SrtCue(scene.StartMs + caption.StartMs, scene.StartMs + caption.EndMs, caption.Text)))
            .OrderBy(cue => cue.StartMs)
            .ThenBy(cue => cue.EndMs)
            .ToArray();

    public static string Write(IEnumerable<SrtCue> cues)
    {
        var builder = new StringBuilder();
        var number = 0;
        foreach (var cue in cues)
        {
            var text = string.Join("\r\n", cue.Text
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (text.Length == 0 || cue.EndMs <= cue.StartMs || cue.StartMs < 0)
            {
                continue;
            }

            builder.Append(++number).Append("\r\n")
                .Append(Time(cue.StartMs)).Append(" --> ").Append(Time(cue.EndMs)).Append("\r\n")
                .Append(text).Append("\r\n\r\n");
        }

        return builder.ToString();
    }

    private static string Time(int milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00},{time.Milliseconds:000}");
    }
}
