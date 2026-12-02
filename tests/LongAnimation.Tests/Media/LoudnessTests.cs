using LongAnimation.Core.Models;
using LongAnimation.Media;

namespace LongAnimation.Tests.Media;

public sealed class LoudnessPlanTests
{
    private static readonly TimelineAudio Audio = new() { TargetLufs = -14, TruePeakDb = -1.5, DuckMusicUnderVoice = true };

    private static LoudnormMeasurement Measured(double inputI, double inputTp) => new(inputI, inputTp, 5, inputI - 10, 0);

    [Fact]
    public void Create_EnoughHeadroom_AppliesFullGainWithoutLimiter()
    {
        var plan = LoudnessPlan.Create(Measured(-20, -10), Audio);

        Assert.Equal(6, plan.GainDb, 3);
        Assert.False(plan.UsesLimiter);
    }

    [Fact]
    public void Create_GainPushesPeaksOverCeiling_UsesLimiter()
    {
        var plan = LoudnessPlan.Create(Measured(-18, -3), Audio);

        Assert.Equal(4, plan.GainDb, 3);
        Assert.True(plan.UsesLimiter);
    }

    [Fact]
    public void Create_PeaksFarAboveLoudness_CapsGainAtMaxLimiterReduction()
    {
        // Wanted +11.62 dB, but the peaks allow only 2.24 dB of clean gain plus 6 dB of limiting.
        var plan = LoudnessPlan.Create(Measured(-25.62, -3.74), Audio);

        Assert.Equal(2.24 + LoudnessPlan.MaxLimiterReductionDb, plan.GainDb, 3);
        Assert.True(plan.UsesLimiter);
    }

    [Fact]
    public void Create_VeryQuietInput_CapsGainAtMaxGain()
    {
        var plan = LoudnessPlan.Create(Measured(-60, -50), Audio);

        Assert.Equal(LoudnessPlan.MaxGainDb, plan.GainDb, 3);
        Assert.False(plan.UsesLimiter);
    }

    [Fact]
    public void Create_TooLoudInput_AttenuatesWithoutLimiter()
    {
        var plan = LoudnessPlan.Create(Measured(-8, 0.5), Audio);

        Assert.Equal(-6, plan.GainDb, 3);
        Assert.False(plan.UsesLimiter);
    }

    [Fact]
    public void Create_AttenuationNotEnoughForPeaks_StillUsesLimiter()
    {
        // -1 dB reaches the target loudness, but peaks need -2.5 dB.
        var plan = LoudnessPlan.Create(Measured(-13, 1), Audio);

        Assert.Equal(-1, plan.GainDb, 3);
        Assert.True(plan.UsesLimiter);
    }

    [Fact]
    public void Create_ExactlyOnTarget_NoGainNoLimiter()
    {
        var plan = LoudnessPlan.Create(Measured(-14, -6), Audio);

        Assert.Equal(0, plan.GainDb, 3);
        Assert.False(plan.UsesLimiter);
    }

    [Fact]
    public void Create_Always_SetsCeilingBelowTruePeakByMargin()
    {
        var plan = LoudnessPlan.Create(Measured(-20, -10), Audio);

        Assert.Equal(Audio.TruePeakDb - LoudnessPlan.LimiterMarginDb, plan.LimiterCeilingDb, 6);
    }

    [Fact]
    public void Create_Always_RoundsGainToHundredths()
    {
        var plan = LoudnessPlan.Create(Measured(-20.123456, -10), Audio);

        Assert.Equal(6.12, plan.GainDb);
    }
}

public sealed class LoudnormMeasurementTests
{
    private const string RealisticStderr = """
        Input #0, wav, from 'mix.wav':
          Duration: 00:00:38.03, bitrate: 3072 kb/s
          Stream #0:0: Audio: pcm_f32le ([3][0][0][0] / 0x0003), 48000 Hz, stereo, flt, 3072 kb/s
        Stream mapping:
          Stream #0:0 -> #0:0 (pcm_f32le (native) -> pcm_s16le (native))
        Output #0, null, to 'pipe:':
        [Parsed_loudnorm_0 @ 000001f5aa91e640]
        {
        	"input_i" : "-23.71",
        	"input_tp" : "-12.93",
        	"input_lra" : "6.20",
        	"input_thresh" : "-34.25",
        	"output_i" : "-14.02",
        	"output_tp" : "-3.20",
        	"output_lra" : "5.80",
        	"output_thresh" : "-24.55",
        	"normalization_type" : "linear",
        	"target_offset" : "0.02"
        }
        [out#0/null @ 000001f5aa8c7a40] video:0KiB audio:7130KiB subtitle:0KiB other streams:0KiB global headers:0KiB muxing overhead: unknown
        size=N/A time=00:00:38.03 bitrate=N/A speed= 412x
        """;

    [Fact]
    public void Parse_RealisticFfmpegOutput_ReadsInputValues()
    {
        var measurement = LoudnormMeasurement.Parse(RealisticStderr);

        Assert.NotNull(measurement);
        Assert.Equal(-23.71, measurement.InputI);
        Assert.Equal(-12.93, measurement.InputTp);
        Assert.Equal(6.20, measurement.InputLra);
        Assert.Equal(-34.25, measurement.InputThresh);
        Assert.Equal(0.02, measurement.TargetOffset);
    }

    [Fact]
    public void Parse_JsonNumbersInsteadOfStrings_ReadsValues()
    {
        var measurement = LoudnormMeasurement.Parse("""
            {"input_i": -20.5, "input_tp": -4, "input_lra": 3.1, "input_thresh": -31, "target_offset": 0.1}
            """);

        Assert.NotNull(measurement);
        Assert.Equal(-20.5, measurement.InputI);
        Assert.Equal(-4, measurement.InputTp);
    }

    [Fact]
    public void Parse_SilentInput_ReturnsNull()
    {
        var stderr = """
            [Parsed_loudnorm_0 @ 0000020a]
            {
            	"input_i" : "-inf",
            	"input_tp" : "-inf",
            	"input_lra" : "0.00",
            	"input_thresh" : "-70.00",
            	"target_offset" : "inf"
            }
            """;

        Assert.Null(LoudnormMeasurement.Parse(stderr));
    }

    [Fact]
    public void Parse_BelowSilenceThreshold_ReturnsNull()
    {
        var stderr = """{"input_i": "-75.0", "input_tp": "-60.0", "input_lra": "0.0", "input_thresh": "-85.0", "target_offset": "0.0"}""";

        Assert.Null(LoudnormMeasurement.Parse(stderr));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ffmpeg version 9.1 Copyright (c) 2000-2026")]
    [InlineData("{ not closed")]
    [InlineData("{ this is: not json }")]
    [InlineData("""{"input_i": "-20", "input_tp": "-3"}""")]
    public void Parse_MissingOrMalformedJson_ReturnsNull(string stderr)
    {
        Assert.Null(LoudnormMeasurement.Parse(stderr));
    }
}

public sealed class LoudnessWarningsTests
{
    private static readonly TimelineAudio Audio = new() { TargetLufs = -14, TruePeakDb = -1.5, DuckMusicUnderVoice = true };

    private static LoudnormMeasurement Measured(double inputI, double inputTp) => new(inputI, inputTp, 5, inputI - 10, 0);

    [Fact]
    public void LoudnessWarnings_NotMeasured_ReturnsOneWarning()
    {
        Assert.Single(VideoRenderer.LoudnessWarnings(null, Audio));
    }

    [Theory]
    [InlineData(-14.0, -3.2)]
    [InlineData(-14.9, -1.5)]
    [InlineData(-13.1, -1.1)]
    public void LoudnessWarnings_WithinTolerance_ReturnsNothing(double inputI, double inputTp)
    {
        Assert.Empty(VideoRenderer.LoudnessWarnings(Measured(inputI, inputTp), Audio));
    }

    [Theory]
    [InlineData(-16.0)]
    [InlineData(-12.0)]
    public void LoudnessWarnings_OutsideLoudnessTolerance_ReturnsOneWarning(double inputI)
    {
        Assert.Single(VideoRenderer.LoudnessWarnings(Measured(inputI, -3), Audio));
    }

    [Fact]
    public void LoudnessWarnings_TruePeakOverLimit_ReturnsOneWarning()
    {
        Assert.Single(VideoRenderer.LoudnessWarnings(Measured(-14, -0.8), Audio));
    }

    [Fact]
    public void LoudnessWarnings_TooQuietAndPeaky_ReturnsTwoWarnings()
    {
        Assert.Equal(2, VideoRenderer.LoudnessWarnings(Measured(-17, -0.5), Audio).Count());
    }
}
