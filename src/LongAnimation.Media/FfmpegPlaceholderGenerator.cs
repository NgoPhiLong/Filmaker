using System.Globalization;
using System.Text;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Media;

/// <summary>Draws a storyboard card (scene id, shot, action, cast) with FFmpeg + libass.</summary>
public sealed class FfmpegPlaceholderGenerator(FfmpegTools tools) : IPlaceholderImageGenerator
{
    private const string ScriptFileName = "card.ass";
    private const string ImageFileName = "card.png";

    public async Task GenerateAsync(PlaceholderCard card, string outputPath, CancellationToken cancellationToken)
    {
        var work = Directory.CreateTempSubdirectory("longanim-card-");
        try
        {
            var fonts = work.CreateSubdirectory(VideoRenderer.FontsDirectoryName);
            foreach (var font in card.FontFiles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                File.Copy(font, Path.Combine(fonts.FullName, Path.GetFileName(font)), overwrite: true);
            }

            await File.WriteAllTextAsync(Path.Combine(work.FullName, ScriptFileName), BuildScript(card), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            var background = "0x" + card.Background.TrimStart('#')[..6];
            var result = await ProcessRunner.RunAsync(
                tools.FfmpegPath,
                ["-hide_banner", "-nostdin", "-y", "-loglevel", "error",
                 "-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"color=c={background}:s={card.Width}x{card.Height}:d=1"),
                 "-vf", $"ass=filename={ScriptFileName}:fontsdir={VideoRenderer.FontsDirectoryName}",
                 "-frames:v", "1", "-update", "1", ImageFileName],
                work.FullName,
                null,
                cancellationToken).ConfigureAwait(false);
            var image = Path.Combine(work.FullName, ImageFileName);
            if (result.ExitCode != 0 || !File.Exists(image))
            {
                throw new InvalidOperationException($"ffmpeg không vẽ được placeholder: {result.ErrorTail(4)}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            File.Copy(image, outputPath, overwrite: true);
        }
        finally
        {
            try
            {
                work.Delete(recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort clean-up of the temp folder.
            }
        }
    }

    /// <summary>Card layout designed on 1080×1920 and scaled to the canvas.</summary>
    internal static string BuildScript(PlaceholderCard card)
    {
        var scale = card.Width / 1080.0;
        int S(double value) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        int Y(double fraction) => (int)Math.Round(card.Height * fraction, MidpointRounding.AwayFromZero);

        var left = S(70);
        var right = card.Width - S(70);
        var top = Y(0.26);
        var bottom = Y(0.81);
        var accent = AssSubtitleWriter.OverrideColor(card.AccentColor);
        var ink = AssSubtitleWriter.OverrideColor(card.InkColor);
        var muted = AssSubtitleWriter.OverrideColor("#7A7A7A");
        string Text(string value) => AssSubtitleWriter.Escape(value);

        var ass = new StringBuilder();
        AssSubtitleWriter.AppendHeader(ass, card.Width, card.Height);
        ass.Append("[V4+ Styles]\n");
        ass.Append("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        var body = card.BodyFontFamily.Replace(',', ' ');
        ass.Append(CultureInfo.InvariantCulture, $"Style: shape,{body},20,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,7,0,0,0,1\n");
        ass.Append(CultureInfo.InvariantCulture, $"Style: card,{body},{S(42)},{AssSubtitleWriter.Color(card.InkColor)},{AssSubtitleWriter.Color(card.InkColor)},&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,8,{S(130)},{S(130)},{top + S(60)},1\n");
        ass.Append(CultureInfo.InvariantCulture, $"Style: footer,{body},{S(30)},&H007A7A7A,&H007A7A7A,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,2,{S(130)},{S(130)},{card.Height - bottom + S(40)},1\n");
        ass.Append('\n');
        ass.Append("[Events]\n");
        ass.Append("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        const string Span = "0:00:00.00,0:00:10.00";
        ass.Append(CultureInfo.InvariantCulture,
            $"Dialogue: 0,{Span},shape,,0,0,0,,{{\\an7\\pos({left},{top})\\p1\\bord{S(6)}\\shad0\\1a&HFF&\\3c{accent}}}m 0 0 l {right - left} 0 l {right - left} {bottom - top} l 0 {bottom - top}{{\\p0}}\n");
        ass.Append(CultureInfo.InvariantCulture,
            $"Dialogue: 1,{Span},shape,,0,0,0,,{{\\an7\\pos({left},{top})\\p1\\bord0\\shad0\\1c{accent}}}m 0 0 l {right - left} 0 l {right - left} {S(22)} l 0 {S(22)}{{\\p0}}\n");

        var content = new StringBuilder();
        content.Append(CultureInfo.InvariantCulture, $"{{\\fn{card.TitleFontFamily.Replace(',', ' ')}\\fs{S(104)}\\c{accent}}}{Text(card.Heading)}");
        content.Append(CultureInfo.InvariantCulture, $"\\N{{\\fn{body}\\fs{S(40)}\\c{muted}}}{Text(card.Subheading)}");
        content.Append(CultureInfo.InvariantCulture, $"\\N{{\\fs{S(24)}}} \\N{{\\fs{S(42)}\\c{ink}}}{Text(card.Body)}");
        if (card.Details.Count > 0)
        {
            content.Append(CultureInfo.InvariantCulture, $"\\N{{\\fs{S(24)}}} ");
            foreach (var detail in card.Details)
            {
                content.Append(CultureInfo.InvariantCulture, $"\\N{{\\fs{S(38)}\\c{ink}}}{Text(detail)}");
            }
        }

        ass.Append(CultureInfo.InvariantCulture, $"Dialogue: 2,{Span},card,,0,0,0,,{content}\n");
        ass.Append(CultureInfo.InvariantCulture, $"Dialogue: 2,{Span},footer,,0,0,0,,{Text(card.Footer)}\n");
        return ass.ToString();
    }
}
