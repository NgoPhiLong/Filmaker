using System.Globalization;
using System.Text;
using Filmaker.Core.Models;
using Filmaker.Core.Timelines;

namespace Filmaker.Media;

/// <summary>Writes timeline captions as an ASS subtitle script burned in by libass (<c>ass</c> filter).</summary>
public static class AssSubtitleWriter
{
    private const string DefaultShadowColor = "#00000080";

    public static string Write(Timeline timeline)
    {
        var ass = new StringBuilder();
        AppendHeader(ass, timeline.Canvas.Width, timeline.Canvas.Height);
        ass.Append("[V4+ Styles]\n");
        ass.Append("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        foreach (var (name, style) in timeline.CaptionStyles.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            ass.Append(StyleLine(name, style)).Append('\n');
        }

        ass.Append('\n');
        ass.Append("[Events]\n");
        ass.Append("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        var events = timeline.Scenes
            .SelectMany(scene => scene.Captions.Select(caption => (Start: scene.StartMs + caption.StartMs, End: scene.StartMs + caption.EndMs, SceneStart: scene.StartMs, Caption: caption)))
            .OrderBy(e => e.Start)
            .ThenBy(e => e.Caption.StyleId, StringComparer.Ordinal);
        foreach (var (start, end, sceneStart, caption) in events)
        {
            timeline.CaptionStyles.TryGetValue(caption.StyleId, out var style);
            var uppercase = style?.Uppercase == true;
            string Body(int eventStart) =>
                (style is { HighlightColor: { } highlight } && caption.Words is { Count: > 0 } words
                    ? Karaoke(caption.Text, words, eventStart, sceneStart, uppercase, style.Color, highlight)
                    : null)
                ?? Escape(uppercase ? caption.Text.ToUpperInvariant() : caption.Text);
            if (caption is { Placement: { } at, Animation: { } animation })
            {
                var canvas = timeline.Canvas;
                foreach (var (from, to, tags) in AnimatedEvents(animation, start, end, at.X * canvas.Width, at.Y * canvas.Height, canvas.Width, canvas.Height))
                {
                    ass.Append(CultureInfo.InvariantCulture, $"Dialogue: 0,{Time(from)},{Time(to)},{caption.StyleId},,0,0,0,,{{{tags}}}{Body(from)}\n");
                }

                continue;
            }

            var placement = caption.Placement is { } point
                ? string.Create(CultureInfo.InvariantCulture,
                    $"{{\\an5\\pos({Math.Round(point.X * timeline.Canvas.Width, MidpointRounding.AwayFromZero)},{Math.Round(point.Y * timeline.Canvas.Height, MidpointRounding.AwayFromZero)})}}")
                : "";
            ass.Append(CultureInfo.InvariantCulture, $"Dialogue: 0,{Time(start)},{Time(end)},{caption.StyleId},,0,0,0,,{placement}{Body(start)}\n");
        }

        return ass.ToString();
    }

    /// <summary>Longest event an eased stretch of animation is approximated with (ASS tags only move linearly).</summary>
    internal const int AnimationStepMs = 40;

    /// <summary>
    /// Events for an animated caption between absolute <paramref name="startMs"/> and <paramref name="endMs"/>,
    /// centred on (<paramref name="x"/>, <paramref name="y"/>) px. Events are cut at every keyframe; eased stretches
    /// are cut further so the linear <c>\move</c>/<c>\t</c>/<c>\fade</c> tags follow the curve. Fully transparent
    /// stretches are left out.
    /// </summary>
    internal static IEnumerable<(int StartMs, int EndMs, string Tags)> AnimatedEvents(
        LayerAnimation animation, int startMs, int endMs, double x, double y, int width, int height)
    {
        var length = endMs - startMs;
        var cuts = LayerAnimations.KeyTimes(animation).Where(t => t > 0 && t < length).Prepend(0).Append(length).ToList();
        var tracks = LayerAnimations.Tracks(animation).Select(track => track.Keys).ToList();
        for (var c = 1; c < cuts.Count; c++)
        {
            int a = cuts[c - 1], b = cuts[c];
            var curved = tracks.Any(keys => Curved(keys, a, b));
            var pieces = curved ? Math.Max(1, (int)Math.Ceiling((b - a) / (double)AnimationStepMs)) : 1;
            for (var p = 0; p < pieces; p++)
            {
                var from = a + (int)Math.Round((b - a) * (double)p / pieces, MidpointRounding.AwayFromZero);
                var to = a + (int)Math.Round((b - a) * (double)(p + 1) / pieces, MidpointRounding.AwayFromZero);
                var duration = (Centiseconds(startMs + to) - Centiseconds(startMs + from)) * 10;
                if (duration <= 0) continue;
                var tags = AnimationTags(animation, from, to, duration, x, y, width, height);
                if (tags is not null)
                {
                    yield return (startMs + from, startMs + to, tags);
                }
            }
        }
    }

    /// <summary>Whether a track follows a non-linear curve between two adjacent cut times.</summary>
    private static bool Curved(IReadOnlyList<Keyframe> keys, int from, int to)
    {
        for (var k = 1; k < keys.Count; k++)
        {
            if (keys[k - 1].AtMs <= from && to <= keys[k].AtMs)
            {
                return keys[k].Easing is not (null or Easing.Linear) && keys[k].Value != keys[k - 1].Value;
            }
        }

        return false;
    }

    /// <summary>Override tags moving linearly from the state at <paramref name="from"/> to the one at <paramref name="to"/>.</summary>
    private static string? AnimationTags(LayerAnimation animation, int from, int to, long durationMs, double x, double y, int width, int height)
    {
        static double At(IReadOnlyList<Keyframe>? track, int atMs, double rest) =>
            track is { Count: > 0 } ? LayerAnimations.Sample(track, atMs) : rest;

        var opacityFrom = At(animation.Opacity, from, 1);
        var opacityTo = At(animation.Opacity, to, 1);
        if (opacityFrom <= 0 && opacityTo <= 0)
        {
            return null;
        }

        static long Pixel(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
        var x1 = Pixel(x + At(animation.X, from, 0) * width);
        var y1 = Pixel(y + At(animation.Y, from, 0) * height);
        var x2 = Pixel(x + At(animation.X, to, 0) * width);
        var y2 = Pixel(y + At(animation.Y, to, 0) * height);
        var tags = new StringBuilder("\\an5");
        if (x1 == x2 && y1 == y2)
        {
            tags.Append(CultureInfo.InvariantCulture, $"\\pos({x1},{y1})");
        }
        else
        {
            tags.Append(CultureInfo.InvariantCulture, $"\\move({x1},{y1},{x2},{y2})");
        }
        var scaleFrom = Number(At(animation.Scale, from, 1) * 100);
        var scaleTo = Number(At(animation.Scale, to, 1) * 100);
        if (scaleFrom != scaleTo)
        {
            tags.Append(CultureInfo.InvariantCulture, $"\\fscx{scaleFrom}\\fscy{scaleFrom}\\t(\\fscx{scaleTo}\\fscy{scaleTo})");
        }
        else if (scaleFrom != "100")
        {
            tags.Append(CultureInfo.InvariantCulture, $"\\fscx{scaleFrom}\\fscy{scaleFrom}");
        }

        if (opacityFrom < 1 || opacityTo < 1)
        {
            static int Alpha(double opacity) => (int)Math.Round(255 * (1 - Math.Clamp(opacity, 0, 1)), MidpointRounding.AwayFromZero);
            int alphaFrom = Alpha(opacityFrom), alphaTo = Alpha(opacityTo);
            tags.Append(CultureInfo.InvariantCulture, $"\\fade({alphaFrom},{alphaTo},{alphaTo},0,{durationMs},{durationMs},{durationMs})");
        }

        return tags.ToString();
    }

    /// <summary>
    /// Caption text with <c>\kf</c> karaoke tags: each word sweeps from the text colour to <paramref name="highlight"/>
    /// while it is spoken, and <c>\k</c> waits through the pauses between words. <c>null</c> when the words do not
    /// spell <paramref name="text"/>, so the caption is written plain instead.
    /// </summary>
    /// <param name="eventStartMs">Absolute start of the subtitle event.</param>
    /// <param name="sceneStartMs">Absolute start of the scene the word times are relative to.</param>
    internal static string? Karaoke(string text, IReadOnlyList<CaptionWord> words, int eventStartMs, int sceneStartMs, bool uppercase, string color, string highlight)
    {
        var body = new StringBuilder();
        body.Append(CultureInfo.InvariantCulture, $"{{\\1c{OverrideColor(highlight)}\\2c{OverrideColor(color)}}}");
        var cursor = Centiseconds(eventStartMs);
        var position = SkipSeparators(text, 0);
        body.Append(Escape(text[..position]));
        var w = 0;
        while (position < text.Length)
        {
            var tokenEnd = text.IndexOfAny(CaptionSeparators, position);
            tokenEnd = tokenEnd < 0 ? text.Length : tokenEnd;
            var next = SkipSeparators(text, tokenEnd);
            if (w >= words.Count || !string.Equals(words[w].Text, text[position..tokenEnd], StringComparison.Ordinal))
            {
                return null;
            }

            var wordStart = Centiseconds(sceneStartMs + words[w].StartMs);
            if (wordStart > cursor)
            {
                body.Append(CultureInfo.InvariantCulture, $"{{\\k{wordStart - cursor}}}");
                cursor = wordStart;
            }

            var duration = Math.Max(0, Centiseconds(sceneStartMs + words[w].EndMs) - cursor);
            cursor += duration;
            var piece = text[position..next];
            body.Append(CultureInfo.InvariantCulture, $"{{\\kf{duration}}}").Append(Escape(uppercase ? piece.ToUpperInvariant() : piece));
            position = next;
            w++;
        }

        return w == words.Count ? body.ToString() : null;
    }

    private static readonly char[] CaptionSeparators = [' ', '\n'];

    private static int SkipSeparators(string text, int position)
    {
        while (position < text.Length && Array.IndexOf(CaptionSeparators, text[position]) >= 0)
        {
            position++;
        }

        return position;
    }

    private static long Centiseconds(int milliseconds) => (long)Math.Round(Math.Max(0, milliseconds) / 10.0, MidpointRounding.AwayFromZero);

    internal static void AppendHeader(StringBuilder ass, int width, int height)
    {
        ass.Append("[Script Info]\n");
        ass.Append("; Generated by filmaker\n");
        ass.Append("ScriptType: v4.00+\n");
        ass.Append(CultureInfo.InvariantCulture, $"PlayResX: {width}\n");
        ass.Append(CultureInfo.InvariantCulture, $"PlayResY: {height}\n");
        ass.Append("WrapStyle: 0\n");
        ass.Append("ScaledBorderAndShadow: yes\n");
        ass.Append("YCbCr Matrix: None\n");
        ass.Append('\n');
    }

    internal static string StyleLine(string name, TimelineCaptionStyle style)
    {
        var boxed = style.BackgroundColor is not null;
        var outline = boxed ? Math.Max(style.OutlinePx, style.SizePx / 6.0) : style.OutlinePx;
        return string.Create(CultureInfo.InvariantCulture,
            $"Style: {name},{style.FontFamily.Replace(',', ' ')},{style.SizePx},{Color(style.Color)},{Color(style.Color)},"
            + $"{Color(style.BackgroundColor ?? style.OutlineColor)},{Color(style.ShadowColor ?? DefaultShadowColor)},0,0,0,0,100,100,0,0,"
            + $"{(boxed ? 3 : 1)},{Number(outline)},{Number(style.ShadowPx)},{Alignment(style.Position)},{style.MarginL},{style.MarginR},{style.MarginV},1");
    }

    /// <summary>Converts <c>#RRGGBB</c> or <c>#RRGGBBAA</c> (AA = opacity) to ASS <c>&amp;HAABBGGRR</c> (AA = transparency).</summary>
    public static string Color(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length is not (6 or 8) || !value.All(char.IsAsciiHexDigit))
        {
            throw new FormatException($"Màu không hợp lệ: {hex}");
        }

        var opacity = value.Length == 8 ? Convert.ToInt32(value[6..8], 16) : 255;
        return string.Create(CultureInfo.InvariantCulture, $"&H{255 - opacity:X2}{value[4..6].ToUpperInvariant()}{value[2..4].ToUpperInvariant()}{value[..2].ToUpperInvariant()}");
    }

    /// <summary>Colour for override tags (<c>\c</c>, <c>\3c</c>): <c>&amp;HBBGGRR&amp;</c>, opacity ignored.</summary>
    public static string OverrideColor(string hex) => "&H" + Color(hex)[4..] + "&";

    /// <summary>ASS time stamp <c>H:MM:SS.cc</c> (centiseconds).</summary>
    public static string Time(int milliseconds)
    {
        var centiseconds = Centiseconds(milliseconds);
        var hours = centiseconds / 360000;
        var minutes = centiseconds / 6000 % 60;
        var seconds = centiseconds / 100 % 60;
        var fraction = centiseconds % 100;
        return string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}.{fraction:00}");
    }

    /// <summary>Keeps text literal: braces would start override blocks and backslashes escape sequences.</summary>
    public static string Escape(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('{', '(')
            .Replace('}', ')')
            .Replace('\\', '/')
            .Replace("\n", "\\N", StringComparison.Ordinal);

    internal static int Alignment(CaptionPosition position) => position switch
    {
        CaptionPosition.Top => 8,
        CaptionPosition.Center => 5,
        _ => 2,
    };

    internal static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
