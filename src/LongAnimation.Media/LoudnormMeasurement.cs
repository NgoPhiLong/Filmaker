using System.Globalization;
using System.Text.Json;

namespace LongAnimation.Media;

/// <summary>First-pass measurement printed by <c>loudnorm=print_format=json</c>.</summary>
public sealed record LoudnormMeasurement(double InputI, double InputTp, double InputLra, double InputThresh, double TargetOffset)
{
    /// <summary>Below this integrated loudness the mix is treated as silence and left untouched.</summary>
    public const double SilenceThreshold = -70;

    /// <summary>Parses the last JSON block in ffmpeg's stderr; <c>null</c> if missing or silent (<c>-inf</c>).</summary>
    public static LoudnormMeasurement? Parse(string stderr)
    {
        var start = stderr.LastIndexOf('{');
        var end = start < 0 ? -1 : stderr.IndexOf('}', start);
        if (start < 0 || end < 0)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(stderr[start..(end + 1)]);
            var root = document.RootElement;
            double? Read(string name) =>
                root.TryGetProperty(name, out var value)
                && double.TryParse(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number)
                    ? number
                    : null;

            if (Read("input_i") is not { } inputI || Read("input_tp") is not { } inputTp || Read("input_lra") is not { } inputLra
                || Read("input_thresh") is not { } inputThresh || Read("target_offset") is not { } offset)
            {
                return null;
            }

            return inputI < SilenceThreshold ? null : new LoudnormMeasurement(inputI, inputTp, inputLra, inputThresh, offset);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
