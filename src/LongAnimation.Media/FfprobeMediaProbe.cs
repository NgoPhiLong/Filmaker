using System.Globalization;
using System.Text.Json;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Media;

/// <summary><see cref="IMediaProbe"/> backed by <c>ffprobe -show_format -show_streams</c>.</summary>
public sealed class FfprobeMediaProbe(FfmpegTools tools) : IMediaProbe
{
    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new MediaProbeException("file không tồn tại");
        }

        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(
                tools.FfprobePath,
                ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", path],
                null,
                null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new MediaProbeException(ex.Message, ex);
        }

        if (result.ExitCode != 0)
        {
            throw new MediaProbeException(FirstLine(result.StandardError) ?? $"ffprobe thoát với mã {result.ExitCode}");
        }

        try
        {
            return Parse(result.StandardOutput);
        }
        catch (JsonException ex)
        {
            throw new MediaProbeException($"không đọc được kết quả ffprobe: {ex.Message}", ex);
        }
    }

    internal static MediaInfo Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        int? width = null;
        int? height = null;
        var hasVideo = false;
        var hasAudio = false;
        double? streamDuration = null;
        if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var stream in streams.EnumerateArray())
            {
                var type = stream.TryGetProperty("codec_type", out var codecType) ? codecType.GetString() : null;
                var attachedPicture = stream.TryGetProperty("disposition", out var disposition)
                    && disposition.TryGetProperty("attached_pic", out var attached)
                    && attached.ValueKind == JsonValueKind.Number
                    && attached.GetInt32() == 1;
                if (type == "video" && !attachedPicture)
                {
                    hasVideo = true;
                    width ??= ReadInt(stream, "width");
                    height ??= ReadInt(stream, "height");
                }
                else if (type == "audio")
                {
                    hasAudio = true;
                }
                else
                {
                    continue;
                }

                if (ReadSeconds(stream, "duration") is { } seconds)
                {
                    streamDuration = Math.Max(streamDuration ?? 0, seconds);
                }
            }
        }

        var duration = root.TryGetProperty("format", out var format) ? ReadSeconds(format, "duration") : null;
        duration ??= streamDuration;
        int? durationMs = duration is > 0 ? (int)Math.Round(duration.Value * 1000, MidpointRounding.AwayFromZero) : null;
        return new MediaInfo(durationMs, width, height, hasVideo, hasAudio);
    }

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0
            ? number
            : null;

    private static double? ReadSeconds(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) && seconds > 0
            ? seconds
            : null;
    }

    private static string? FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
}
