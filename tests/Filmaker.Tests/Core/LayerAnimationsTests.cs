using Filmaker.Core.Models;
using Filmaker.Core.Timelines;
using static Filmaker.Tests.TestSupport.TestData;

namespace Filmaker.Tests.Core;

public sealed class LayerAnimationsTests
{
    [Fact]
    public void FromPresets_Fade_OnlyFadesTheLayerIn()
    {
        var animation = LayerAnimations.FromPresets(LayerEntrance.Fade, null, 2000, 350);

        Assert.NotNull(animation);
        Assert.Equal([Key(0, 0), Key(350, 1)], animation.Opacity!);
        Assert.Null(animation.X);
        Assert.Null(animation.Y);
        Assert.Null(animation.Scale);
    }

    [Theory]
    [InlineData(LayerEntrance.SlideLeft, "x", 0.15)]
    [InlineData(LayerEntrance.SlideRight, "x", -0.15)]
    [InlineData(LayerEntrance.SlideUp, "y", 0.08)]
    [InlineData(LayerEntrance.SlideDown, "y", -0.08)]
    public void FromPresets_SlideIn_ComesFromTheOppositeSideAndEasesOut(LayerEntrance entrance, string track, double from)
    {
        var animation = LayerAnimations.FromPresets(entrance, null, 2000, 350)!;

        var keys = track == "x" ? animation.X : animation.Y;
        Assert.Equal([Key(0, from), Key(350, 0, Easing.EaseOut)], keys!);
        Assert.Null(track == "x" ? animation.Y : animation.X);
        Assert.Equal([Key(0, 0), Key(350, 1)], animation.Opacity!);
    }

    [Theory]
    [InlineData(LayerExit.SlideLeft, "x", -0.15)]
    [InlineData(LayerExit.SlideDown, "y", 0.08)]
    public void FromPresets_SlideOut_LeavesInItsDirectionAndEasesIn(LayerExit exit, string track, double to)
    {
        var animation = LayerAnimations.FromPresets(null, exit, 2000, 350)!;

        var keys = track == "x" ? animation.X : animation.Y;
        Assert.Equal([Key(1650, 0), Key(2000, to, Easing.EaseIn)], keys!);
        Assert.Equal([Key(1650, 1), Key(2000, 0)], animation.Opacity!);
    }

    [Fact]
    public void FromPresets_Pop_GrowsFromSmallerWhileFadingIn()
    {
        var animation = LayerAnimations.FromPresets(LayerEntrance.Pop, null, 2000, 350)!;

        Assert.Equal([Key(0, LayerAnimations.PopScale), Key(350, 1, Easing.EaseOut)], animation.Scale!);
        Assert.Equal([Key(0, 0), Key(350, 1)], animation.Opacity!);
    }

    [Fact]
    public void FromPresets_Move_SlidesFromThePreviousPositionWithoutFading()
    {
        var animation = LayerAnimations.FromPresets(LayerEntrance.Move, null, 2000, 350, moveFromX: 0.45)!;

        Assert.Equal([Key(0, 0.45), Key(350, 0, Easing.EaseInOut)], animation.X!);
        Assert.Null(animation.Opacity);
        Assert.Null(LayerAnimations.FromPresets(LayerEntrance.Move, null, 2000, 350, moveFromX: 0));
    }

    [Fact]
    public void FromPresets_InAndOutLongerThanLayer_ShareItAndMergeTheJunction()
    {
        var animation = LayerAnimations.FromPresets(LayerEntrance.Fade, LayerExit.Fade, 500, 350)!;

        Assert.Equal([Key(0, 0), Key(250, 1), Key(500, 0)], animation.Opacity!);
    }

    [Fact]
    public void FromPresets_EntranceLongerThanLayer_LastsTheWholeLayer()
    {
        var animation = LayerAnimations.FromPresets(LayerEntrance.Fade, null, 200, 350)!;

        Assert.Equal([Key(0, 0), Key(200, 1)], animation.Opacity!);
    }

    [Theory]
    [InlineData(0, 2000)]
    [InlineData(350, 0)]
    public void FromPresets_NoDurationOrNoLayer_IsNull(int durationMs, int lengthMs) =>
        Assert.Null(LayerAnimations.FromPresets(LayerEntrance.Pop, LayerExit.Fade, lengthMs, durationMs));

    [Fact]
    public void FromPresets_NoPresets_IsNull() => Assert.Null(LayerAnimations.FromPresets(null, null, 2000, 350));

    [Theory]
    [InlineData(-5, 0.2)]
    [InlineData(100, 0.2)]
    [InlineData(300, 0.4)]
    [InlineData(900, 0.6 + 0.4 * 0.25)]
    [InlineData(1300, 1)]
    [InlineData(5000, 1)]
    public void Sample_HoldsOutsideKeysAndFollowsEachSegmentsEasing(double atMs, double expected) =>
        Assert.Equal(expected, LayerAnimations.Sample(Keys("100:0.2|500:0.6|1300:1:EaseIn"), atMs), 9);

    [Theory]
    [InlineData(Easing.Linear, 0.25, 0.25)]
    [InlineData(Easing.EaseIn, 0.5, 0.25)]
    [InlineData(Easing.EaseOut, 0.5, 0.75)]
    [InlineData(Easing.EaseInOut, 0.5, 0.5)]
    [InlineData(Easing.EaseInOut, 2, 1)]
    public void Ease_ShapesClampedProgress(Easing easing, double progress, double expected) =>
        Assert.Equal(expected, LayerAnimations.Ease(easing, progress), 9);

    [Theory]
    [InlineData("0:1", null)]
    [InlineData("0:0|300:1:Linear", null)]
    [InlineData("0:0|300:1|700:1|1000:0", null)]
    [InlineData("0:1|1000:0", null)]
    [InlineData("0:0.5", "opacity chỉ nhận giá trị 0 hoặc 1.")]
    [InlineData("0:0|300:1:EaseOut", "opacity chỉ chuyển đổi tuyến tính (linear).")]
    [InlineData("0:1|300:0|600:1", "opacity chỉ được hiện dần một lần rồi mờ dần một lần.")]
    [InlineData("0:0|300:1|600:0|900:1", "opacity chỉ được hiện dần một lần rồi mờ dần một lần.")]
    [InlineData("0:0|300:0", "opacity khiến lớp bị ẩn suốt thời gian hiển thị.")]
    public void OpacityProblem_AcceptsOnlyOneFadeInThenOneFadeOut(string track, string? expected) =>
        Assert.Equal(expected, LayerAnimations.OpacityProblem(Keys(track)));

    [Theory]
    [InlineData("0:0|250:1|500:0", "0-250", "250-500")]
    [InlineData("2000:1|2600:0", null, "2000-2600")]
    [InlineData("0:1", null, null)]
    public void Fades_FindTheRiseAndTheFall(string track, string? fadeIn, string? fadeOut)
    {
        var (rise, fall) = LayerAnimations.Fades(Keys(track));

        Assert.Equal(fadeIn, rise is null ? null : $"{rise.StartMs}-{rise.EndMs}");
        Assert.Equal(fadeOut, fall is null ? null : $"{fall.StartMs}-{fall.EndMs}");
    }

    [Fact]
    public void KeyTimesAndTracks_CoverEveryTrackInOrder()
    {
        var animation = LayerAnimations.FromPresets(LayerEntrance.SlideUp, LayerExit.Fade, 2000, 350)!;

        Assert.Equal([0, 350, 1650, 2000], LayerAnimations.KeyTimes(animation));
        Assert.Equal(["y", "opacity"], LayerAnimations.Tracks(animation).Select(track => track.Name));
    }
}
