using Filmaker.Core.Models;
using Filmaker.Media;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Media;

public sealed class LayeredVideoTests
{
    [FfmpegFact]
    public async Task Render_LayersSwitchAt15FpsAndPreserveBackgroundAndBackplate()
    {
        using var temp = new TempDirectory("layered-render");
        await MediaFactory.ImageAsync(temp.Combine("background.png"), 270, 480, "blue");
        await MediaFactory.ImageAsync(temp.Combine("red.png"), 40, 20, "red");
        await MediaFactory.ImageAsync(temp.Combine("green.png"), 40, 20, "green");
        await MediaFactory.ImageAsync(temp.Combine("yellow.png"), 40, 40, "yellow");
        var source = TestData.Timeline();
        var scene = source.Scenes[0] with
        {
            StartMs = 0,
            DurationMs = 4000,
            TransitionIn = null,
            Visual = new TimelineVisual { AssetId = "background", Fit = VisualFit.Contain },
            Voice = [],
            Sfx = [],
            Captions = [],
            Overlays =
            [
                new TimelineOverlay { AssetId = "red", StartMs = 0, EndMs = 2000, X = 0.10, Y = 0.25, Width = 0.40, Height = 0.25, WhiteBackplate = true },
                new TimelineOverlay { AssetId = "green", StartMs = 2000, EndMs = 4000, X = 0.10, Y = 0.25, Width = 0.40, Height = 0.25 },
                new TimelineOverlay { AssetId = "yellow", StartMs = 1000, EndMs = 3000, X = 0.60, Y = 0.25, Width = 0.30, Height = 0.20 },
            ],
        };
        var timeline = source with
        {
            Canvas = new TimelineCanvas { Width = 270, Height = 480, Fps = 15, Background = "#000000" },
            DurationMs = 4000,
            Assets =
            [
                new TimelineAsset { Id = "background", Type = AssetType.Image, Path = "background.png" },
                new TimelineAsset { Id = "red", Type = AssetType.Image, Path = "red.png" },
                new TimelineAsset { Id = "green", Type = AssetType.Image, Path = "green.png" },
                new TimelineAsset { Id = "yellow", Type = AssetType.Image, Path = "yellow.png" },
            ],
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>(),
            Scenes = [scene],
            Music = [],
            Audio = source.Audio with { Normalize = false },
        };

        var result = await new VideoRenderer(FfmpegFactAttribute.Tools).RenderAsync(
            timeline, temp.Combine("timeline.json"), new RenderOptions { Preset = "ultrafast", Crf = 0 }, null, CancellationToken.None);

        Assert.Equal(15, result.Fps);
        Assert.Equal(60, result.TotalFrames);
        var before = await ReadFrameAsync(temp, result.OutputPath, 0.5);
        var during = await ReadFrameAsync(temp, result.OutputPath, 1.5);
        var atChange = await ReadFrameAsync(temp, result.OutputPath, 2.0);
        var after = await ReadFrameAsync(temp, result.OutputPath, 2.5);
        var final = await ReadFrameAsync(temp, result.OutputPath, 3.5);
        AssertColor(Pixel(before, 80, 180), "red");
        AssertColor(Pixel(before, 80, 125), "white");
        AssertColor(Pixel(before, 200, 160), "blue");
        AssertColor(Pixel(during, 200, 160), "yellow");
        AssertColor(Pixel(atChange, 80, 180), "green");
        AssertColor(Pixel(after, 80, 180), "green");
        AssertColor(Pixel(after, 80, 125), "blue");
        AssertColor(Pixel(after, 200, 160), "yellow");
        AssertColor(Pixel(final, 200, 160), "blue");
    }

    [FfmpegFact]
    public async Task Render_ReusedTransparentSpriteSurvivesTransitionAndLandscapeClipIsContained()
    {
        using var temp = new TempDirectory("layered-transition");
        await MediaFactory.ImageAsync(temp.Combine("background.png"), 270, 480, "blue");
        await MediaFactory.RunAsync("-f", "lavfi", "-i",
            "color=c=black@0.0:s=40x40:d=1,format=rgba,drawbox=x=10:y=10:w=20:h=20:color=red@1:t=fill:replace=1",
            "-frames:v", "1", "-update", "1", temp.Combine("sprite.png"));
        await MediaFactory.RunAsync("-f", "lavfi", "-i", "color=c=blue:s=320x180:r=15:d=2",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", temp.Combine("clip.mp4"));
        var source = TestData.Timeline();
        var overlay = new TimelineOverlay { AssetId = "sprite", StartMs = 0, EndMs = 2000, X = 0.1, Y = 0.35, Width = 0.4, Height = 0.25 };
        var first = source.Scenes[0] with
        {
            StartMs = 0, DurationMs = 2000, TransitionIn = null,
            Visual = new TimelineVisual { AssetId = "background", Fit = VisualFit.Contain },
            Voice = [], Sfx = [], Captions = [], Overlays = [overlay],
        };
        var second = first with
        {
            Id = "s2", StartMs = 2000,
            TransitionIn = new TimelineTransition { Type = TransitionType.Fade, DurationMs = 400 },
            Visual = new TimelineVisual { AssetId = "clip", Fit = VisualFit.Contain },
        };
        var timeline = source with
        {
            Canvas = new TimelineCanvas { Width = 270, Height = 480, Fps = 15, Background = "#000000" },
            DurationMs = 4000,
            Assets =
            [
                new TimelineAsset { Id = "background", Type = AssetType.Image, Path = "background.png" },
                new TimelineAsset { Id = "clip", Type = AssetType.Video, Path = "clip.mp4" },
                new TimelineAsset { Id = "sprite", Type = AssetType.Image, Path = "sprite.png" },
            ],
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>(),
            Scenes = [first, second], Music = [], Audio = source.Audio with { Normalize = false },
        };

        var result = await new VideoRenderer(FfmpegFactAttribute.Tools).RenderAsync(
            timeline, temp.Combine("timeline.json"), new RenderOptions { Preset = "ultrafast", Crf = 0 }, null, CancellationToken.None);

        Assert.Equal(60, result.TotalFrames);
        foreach (var time in new[] { 1.8, 2.0, 2.2, 2.5 })
        {
            var frame = await ReadFrameAsync(temp, result.OutputPath, time);
            AssertColor(Pixel(frame, 80, 228), "red");
        }

        var clipFrame = await ReadFrameAsync(temp, result.OutputPath, 2.5);
        AssertColor(Pixel(clipFrame, 10, 10), "black");
        AssertColor(Pixel(clipFrame, 200, 240), "blue");
        AssertColor(Pixel(clipFrame, 35, 177), "blue");
    }

    [FfmpegFact]
    public async Task Render_ContainBlurFillsBandsWithBlurredPictureForStillsAndClips()
    {
        using var temp = new TempDirectory("layered-blur-fill");
        await MediaFactory.ImageAsync(temp.Combine("still.png"), 320, 180, "red");
        await MediaFactory.RunAsync("-f", "lavfi", "-i", "color=c=green:s=320x180:r=15:d=2",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", temp.Combine("clip.mp4"));
        var source = TestData.Timeline();
        var first = source.Scenes[0] with
        {
            StartMs = 0, DurationMs = 2000, TransitionIn = null,
            Visual = new TimelineVisual { AssetId = "still", Fit = VisualFit.ContainBlur },
            Voice = [], Sfx = [], Captions = [], Overlays = null,
        };
        var second = first with { Id = "s2", StartMs = 2000, Visual = new TimelineVisual { AssetId = "clip", Fit = VisualFit.ContainBlur } };
        var timeline = source with
        {
            Canvas = new TimelineCanvas { Width = 270, Height = 480, Fps = 15, Background = "#000000" },
            DurationMs = 4000,
            Assets =
            [
                new TimelineAsset { Id = "still", Type = AssetType.Image, Path = "still.png" },
                new TimelineAsset { Id = "clip", Type = AssetType.Video, Path = "clip.mp4" },
            ],
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>(),
            Scenes = [first, second], Music = [], Audio = source.Audio with { Normalize = false },
        };

        var result = await new VideoRenderer(FfmpegFactAttribute.Tools).RenderAsync(
            timeline, temp.Combine("timeline.json"), new RenderOptions { Preset = "ultrafast", Crf = 0 }, null, CancellationToken.None);

        var still = await ReadFrameAsync(temp, result.OutputPath, 1.0);
        var clip = await ReadFrameAsync(temp, result.OutputPath, 3.0);
        foreach (var y in new[] { 60, 240, 420 })
        {
            AssertColor(Pixel(still, 135, y), "red");
            AssertColor(Pixel(clip, 135, y), "green");
        }

        Assert.True(Pixel(still, 135, 60).R < Pixel(still, 135, 240).R, "The fill should be darker than the picture.");
    }

    [FfmpegFact]
    public async Task Render_AnimatedLayersSlideScaleAndFadeWithTheirBackplate()
    {
        using var temp = new TempDirectory("layered-animation");
        await MediaFactory.ImageAsync(temp.Combine("background.png"), 270, 480, "blue");
        await MediaFactory.ImageAsync(temp.Combine("red.png"), 40, 20, "red");
        await MediaFactory.ImageAsync(temp.Combine("yellow.png"), 40, 40, "yellow");
        await MediaFactory.ImageAsync(temp.Combine("green.png"), 20, 20, "green");
        var source = TestData.Timeline();
        static Keyframe Key(int atMs, double value) => new() { AtMs = atMs, Value = value };
        var scene = source.Scenes[0] with
        {
            StartMs = 0, DurationMs = 3000, TransitionIn = null,
            Visual = new TimelineVisual { AssetId = "background", Fit = VisualFit.Contain },
            Voice = [], Sfx = [], Captions = [],
            Overlays =
            [
                new TimelineOverlay
                {
                    AssetId = "red", StartMs = 0, EndMs = 3000, X = 0.10, Y = 0.25, Width = 0.40, Height = 0.25, WhiteBackplate = true,
                    Animation = new LayerAnimation { X = [Key(0, 0.3), Key(1000, 0)], Opacity = [Key(2000, 1), Key(2600, 0)] },
                },
                new TimelineOverlay
                {
                    AssetId = "yellow", StartMs = 0, EndMs = 3000, X = 0.60, Y = 0.60, Width = 0.30, Height = 0.20,
                    Animation = new LayerAnimation { Scale = [Key(0, 0.5), Key(1000, 1)], Opacity = [Key(2000, 1), Key(2600, 0)] },
                },
                new TimelineOverlay
                {
                    AssetId = "green", StartMs = 0, EndMs = 3000, X = 0.60, Y = 0.05, Width = 0.30, Height = 0.15,
                    Animation = new LayerAnimation { Opacity = [Key(500, 0), Key(1000, 1)] },
                },
            ],
        };
        var timeline = source with
        {
            Canvas = new TimelineCanvas { Width = 270, Height = 480, Fps = 15, Background = "#000000" },
            DurationMs = 3000,
            Assets =
            [
                new TimelineAsset { Id = "background", Type = AssetType.Image, Path = "background.png" },
                new TimelineAsset { Id = "red", Type = AssetType.Image, Path = "red.png" },
                new TimelineAsset { Id = "yellow", Type = AssetType.Image, Path = "yellow.png" },
                new TimelineAsset { Id = "green", Type = AssetType.Image, Path = "green.png" },
            ],
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>(),
            Scenes = [scene], Music = [], Audio = source.Audio with { Normalize = false },
        };

        var result = await new VideoRenderer(FfmpegFactAttribute.Tools).RenderAsync(
            timeline, temp.Combine("timeline.json"), new RenderOptions { Preset = "ultrafast", Crf = 0 }, null, CancellationToken.None);

        var start = await ReadFrameAsync(temp, result.OutputPath, 0);
        var settled = await ReadFrameAsync(temp, result.OutputPath, 1.5);
        var gone = await ReadFrameAsync(temp, result.OutputPath, 2.8);
        AssertColor(Pixel(start, 160, 180), "red");
        AssertColor(Pixel(start, 60, 180), "blue");
        AssertColor(Pixel(start, 160, 130), "white");
        AssertColor(Pixel(settled, 60, 180), "red");
        AssertColor(Pixel(settled, 60, 130), "white");
        AssertColor(Pixel(settled, 160, 180), "blue");
        AssertColor(Pixel(gone, 60, 180), "blue");
        AssertColor(Pixel(gone, 60, 130), "blue");

        AssertColor(Pixel(start, 202, 335), "yellow");
        AssertColor(Pixel(start, 170, 300), "blue");
        AssertColor(Pixel(settled, 170, 300), "yellow");
        AssertColor(Pixel(gone, 202, 335), "blue");

        AssertColor(Pixel(start, 202, 60), "blue");
        AssertColor(Pixel(settled, 202, 60), "green");
    }

    private static async Task<byte[]> ReadFrameAsync(TempDirectory temp, string video, double seconds)
    {
        var raw = temp.Combine($"frame-{seconds}.rgb");
        var result = await ProcessRunner.RunAsync(FfmpegFactAttribute.Tools.FfmpegPath,
            ["-hide_banner", "-nostdin", "-loglevel", "error", "-ss", MediaFactory.Invariant($"{seconds}"), "-i", video,
                "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-y", raw],
            temp.Root, null, CancellationToken.None);
        Assert.True(result.ExitCode == 0, result.StandardError);
        var bytes = await File.ReadAllBytesAsync(raw);
        Assert.Equal(270 * 480 * 3, bytes.Length);
        return bytes;
    }

    private static (byte R, byte G, byte B) Pixel(byte[] bytes, int x, int y)
    {
        var index = (y * 270 + x) * 3;
        return (bytes[index], bytes[index + 1], bytes[index + 2]);
    }

    private static void AssertColor((byte R, byte G, byte B) pixel, string color)
    {
        var matches = color switch
        {
            "red" => pixel.R > 180 && pixel.G < 60 && pixel.B < 60,
            "green" => pixel.G > 75 && pixel.R < 60 && pixel.B < 60,
            "yellow" => pixel.R > 180 && pixel.G > 180 && pixel.B < 60,
            "blue" => pixel.B > 180 && pixel.R < 60 && pixel.G < 60,
            "black" => pixel.R < 40 && pixel.G < 40 && pixel.B < 40,
            "white" => pixel.R > 200 && pixel.G > 200 && pixel.B > 200,
            _ => false,
        };
        Assert.True(matches, $"Expected {color}, got {pixel}.");
    }
}
