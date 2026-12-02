using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Core;

public sealed class SceneTimingTests
{
    private static readonly BrandTiming Timing = TestData.Brand().Timing;

    [Theory]
    [InlineData(7.0, 7000)]
    [InlineData(2.5004, 2500)]
    [InlineData(0.5, 1200)]
    public void Plan_NoDialogue_UsesEstimateWithMinimum(double estimatedSec, int expectedMs)
    {
        var plan = SceneTiming.Plan(TestData.Scene("s1", Beat.Setup, estimatedSec), Timing, []);

        Assert.Empty(plan.Lines);
        Assert.Equal(expectedMs, plan.DurationMs);
    }

    [Fact]
    public void Plan_TwoLines_LeadInGapAndTail()
    {
        var scene = TestData.Scene("s1", Beat.Setup, 3, TestData.Line("Một"), TestData.Line("Hai"));

        var plan = SceneTiming.Plan(scene, Timing, [1000, 800]);

        Assert.Equal(new[] { new LineSlot(150, 1000), new LineSlot(1350, 800) }, plan.Lines);
        Assert.Equal(2500, plan.DurationMs);
    }

    [Fact]
    public void Plan_LinePauses_ShiftFollowingLines()
    {
        var scene = TestData.Scene(
            "s1",
            Beat.Setup,
            3,
            TestData.Line("Một") with { PauseBeforeSec = 0.5, PauseAfterSec = 0.25 },
            TestData.Line("Hai"));

        var plan = SceneTiming.Plan(scene, Timing, [1000, 800]);

        Assert.Equal(new[] { new LineSlot(650, 1000), new LineSlot(2100, 800) }, plan.Lines);
        Assert.Equal(3250, plan.DurationMs);
    }

    [Fact]
    public void Plan_ShortLine_IsPaddedToMinimumSceneLength()
    {
        var plan = SceneTiming.Plan(TestData.Scene("s1", Beat.Hook, 1, TestData.Line("Ừ")), Timing, [300]);

        Assert.Equal(new LineSlot(150, 300), Assert.Single(plan.Lines));
        Assert.Equal(1200, plan.DurationMs);
    }

    [Fact]
    public void EstimatePlan_UsesSyllableEstimate()
    {
        using var studio = new StudioFixture();
        var scene = TestData.Scene("s1", Beat.Hook, 2.5, TestData.Line("Ủa... lương mới về hôm qua mà?"));

        var plan = SceneTiming.EstimatePlan(scene, studio.Library);

        Assert.Equal(new LineSlot(150, 1967), Assert.Single(plan.Lines));
        Assert.Equal(150 + 1967 + 350, plan.DurationMs);
    }

    [Fact]
    public void SpeedFor_PrefersLineThenSpeakerDefault()
    {
        var character = TestData.Character() with { Voice = TestData.Character().Voice with { DefaultSpeed = 1.25 } };
        using var studio = StudioFixture.Create(character: character);

        Assert.Equal(0.8, SceneTiming.SpeedFor(TestData.Line("a") with { Speed = 0.8 }, studio.Library));
        Assert.Equal(1.25, SceneTiming.SpeedFor(TestData.Line("a"), studio.Library));
        Assert.Equal(1.0, SceneTiming.SpeedFor(TestData.Line("a", Story.Narrator), studio.Library));
        Assert.Equal(1.0, SceneTiming.SpeedFor(TestData.Line("a", "unknown"), studio.Library));
    }
}

public sealed class MotionMathTests
{
    [Theory]
    [InlineData(1.0, 0.5, 0.5)]
    [InlineData(0.5, 0.5, 0.5)]
    [InlineData(2.0, 0.25, 0.75)]
    [InlineData(1.25, 0.4, 0.6)]
    public void CenterRange_KeepsVisibleWindowInsideImage(double scale, double min, double max)
    {
        var range = MotionMath.CenterRange(scale);

        Assert.Equal(min, range.Min, 9);
        Assert.Equal(max, range.Max, 9);
    }

    [Theory]
    [InlineData(1.25, 0.1, 0.4)]
    [InlineData(1.25, 0.9, 0.6)]
    [InlineData(1.25, 0.45, 0.45)]
    [InlineData(1.0, 0.3, 0.5)]
    public void ClampCenter_ClampsToRange(double scale, double center, double expected)
    {
        Assert.Equal(expected, MotionMath.ClampCenter(scale, center), 9);
    }

    [Fact]
    public void NeedsClamp_BrandPresets_AreAlreadyInside()
    {
        Assert.All(TestData.Brand().MotionPresets.Values, preset => Assert.False(MotionMath.NeedsClamp(preset)));
    }

    [Fact]
    public void Clamp_PanOutsideImage_MovesCentreInside()
    {
        var motion = TestData.Motion(1, 0.4, 0.5, 1.25, 0.95, 0.5);

        Assert.True(MotionMath.NeedsClamp(motion));
        var clamped = MotionMath.Clamp(motion);

        Assert.Equal(0.5, clamped.From.X, 9);
        Assert.Equal(0.6, clamped.To.X, 9);
        Assert.Equal(motion.To.Scale, clamped.To.Scale);
        Assert.False(MotionMath.NeedsClamp(clamped));
    }
}
