using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Media;

public sealed class FfmpegSceneImageComposerTests
{
    [FfmpegFact]
    public async Task GenerateAsync_RendersSpriteAtRequestedPositionOverBackground()
    {
        using var temp = new TempDirectory();
        var tools = FfmpegTools.Locate();
        var sprite = temp.Combine("sprite.png");
        var create = await ProcessRunner.RunAsync(
            tools.FfmpegPath,
            ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=red:s=64x64:d=1",
                "-frames:v", "1", "-update", "1", "-y", sprite],
            temp.Root, null, CancellationToken.None);
        Assert.True(create.ExitCode == 0, create.StandardError);

        var output = temp.Combine("scene.png");
        var composition = new SceneComposition(
            320, 480, "#0000FF", null, 0.80,
            [new CompositeLayer(sprite, StagePosition.Left, IsFace: false)]);
        await new FfmpegSceneImageComposer(tools).GenerateAsync(composition, output, CancellationToken.None);

        var raw = temp.Combine("scene.rgb");
        var decode = await ProcessRunner.RunAsync(
            tools.FfmpegPath,
            ["-hide_banner", "-loglevel", "error", "-i", output, "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-y", raw],
            temp.Root, null, CancellationToken.None);
        Assert.True(decode.ExitCode == 0, decode.StandardError);
        var pixels = await File.ReadAllBytesAsync(raw);
        Assert.Equal(320 * 480 * 3, pixels.Length);
        static (byte R, byte G, byte B) Pixel(byte[] bytes, int x, int y)
        {
            var index = (y * 320 + x) * 3;
            return (bytes[index], bytes[index + 1], bytes[index + 2]);
        }

        var left = Pixel(pixels, 80, 240);
        var right = Pixel(pixels, 300, 240);
        Assert.True(left.R > 220 && left.B < 30, $"Expected red sprite, got {left}");
        Assert.True(right.B > 220 && right.R < 30, $"Expected blue background, got {right}");
    }
}
