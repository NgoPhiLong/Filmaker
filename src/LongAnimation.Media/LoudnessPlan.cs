using LongAnimation.Core.Models;

namespace LongAnimation.Media;

/// <summary>
/// Linear loudness normalisation: one fixed gain towards the target (dynamics untouched), plus a peak limiter only
/// when that gain would push peaks over the true-peak ceiling. Limiting is capped at
/// <see cref="MaxLimiterReductionDb"/>; beyond that the gain is reduced and the video stays below the target
/// (the renderer measures the encoded file and reports the real result).
/// </summary>
/// <remarks>
/// Replaces FFmpeg <c>loudnorm</c>, whose dynamic fallback over-amplifies sparse mixes (e.g. SFX without voice).
/// </remarks>
public sealed record LoudnessPlan(double GainDb, bool UsesLimiter, double LimiterCeilingDb)
{
    public const double MaxLimiterReductionDb = 6;
    public const double MaxGainDb = 30;

    /// <summary>The limiter works on sample peaks; this margin absorbs inter-sample and AAC overshoot.</summary>
    public const double LimiterMarginDb = 0.5;

    public static LoudnessPlan Create(LoudnormMeasurement source, TimelineAudio audio)
    {
        var wanted = audio.TargetLufs - source.InputI;
        var headroom = audio.TruePeakDb - source.InputTp;
        var gain = Math.Round(Math.Min(wanted, Math.Min(headroom + MaxLimiterReductionDb, MaxGainDb)), 2);
        return new LoudnessPlan(gain, UsesLimiter: gain > headroom + 0.005, LimiterCeilingDb: audio.TruePeakDb - LimiterMarginDb);
    }
}

/// <summary>Loudness of the mix before and of the encoded file after normalisation.</summary>
public sealed record LoudnessReport(LoudnormMeasurement Source, LoudnessPlan Plan, LoudnormMeasurement? Output);
