using LongAnimation.Core.Timelines;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Media;

/// <summary>Runs the real ffprobe against small files made with ffmpeg.</summary>
public sealed class FfprobeMediaProbeTests : IDisposable
{
    private readonly TempDirectory _temp = new("probe");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task MissingFile_ThrowsWithoutRunningFfprobe()
    {
        var probe = new FfprobeMediaProbe(new FfmpegTools("missing-ffmpeg", "missing-ffprobe"));

        var ex = await Assert.ThrowsAsync<MediaProbeException>(() => probe.ProbeAsync(_temp.Combine("nope.wav"), CancellationToken.None));

        Assert.Equal("file không tồn tại", ex.Message);
    }

    [Fact]
    public async Task FfprobeCannotStart_ThrowsProbeException()
    {
        var file = _temp.WriteText("voice.wav", "RIFF");
        var probe = new FfprobeMediaProbe(new FfmpegTools("missing-ffmpeg", _temp.Combine("missing-ffprobe.exe")));

        var ex = await Assert.ThrowsAsync<MediaProbeException>(() => probe.ProbeAsync(file, CancellationToken.None));

        Assert.IsType<InvalidOperationException>(ex.InnerException);
    }

    [FfmpegFact]
    public async Task Image_ReportsSizeWithoutAudio()
    {
        var image = await MediaFactory.ImageAsync(_temp.Combine("s01.png"), 720, 1280);

        var info = await Probe(image);

        Assert.Equal(720, info.Width);
        Assert.Equal(1280, info.Height);
        Assert.True(info.HasVideo);
        Assert.False(info.HasAudio);
    }

    [FfmpegFact]
    public async Task Audio_ReportsExactDurationWithoutVideo()
    {
        var tone = await MediaFactory.ToneAsync(_temp.Combine("thoại của Long.wav"), 1.5);

        var info = await Probe(tone);

        Assert.Equal(new MediaInfo(1500, null, null, HasVideo: false, HasAudio: true), info);
    }

    [FfmpegFact]
    public async Task Clip_ReportsSizeAndDuration()
    {
        var clip = await MediaFactory.ClipAsync(_temp.Combine("clips/s02.mp4"), 540, 960, 1);

        var info = await Probe(clip);

        Assert.Equal(540, info.Width);
        Assert.Equal(960, info.Height);
        Assert.True(info.HasVideo);
        Assert.False(info.HasAudio);
        Assert.InRange(info.DurationMs ?? 0, 950, 1100);
    }

    [FfmpegFact]
    public async Task CorruptAudio_ThrowsProbeException()
    {
        var file = _temp.WriteText("broken.wav", "this is not audio");

        var ex = await Assert.ThrowsAsync<MediaProbeException>(() => Probe(file));

        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    private static Task<MediaInfo> Probe(string path) =>
        new FfprobeMediaProbe(FfmpegFactAttribute.Tools).ProbeAsync(path, CancellationToken.None);
}

/// <summary>Draws real storyboard cards with ffmpeg + libass and the repository's brand fonts.</summary>
public sealed class FfmpegPlaceholderGeneratorTests : IDisposable
{
    private readonly TempDirectory _temp = new("card");

    public void Dispose() => _temp.Dispose();

    [FfmpegTheory]
    [InlineData(1080, 1920)]
    [InlineData(720, 1280)]
    public async Task GenerateAsync_DrawsCardAtCanvasSize(int width, int height)
    {
        var output = _temp.Combine($"stories/ep01/assets/placeholders/s01-{width}.png");
        var plain = await MediaFactory.ImageAsync(_temp.Combine($"plain-{width}.png"), width, height, "0xFFF8E7");

        await new FfmpegPlaceholderGenerator(FfmpegFactAttribute.Tools).GenerateAsync(Card(width, height), output, CancellationToken.None);

        var info = await new FfprobeMediaProbe(FfmpegFactAttribute.Tools).ProbeAsync(output, CancellationToken.None);
        Assert.Equal(width, info.Width);
        Assert.Equal(height, info.Height);

        // A blank card compresses to almost nothing; the frame, heading and text lines must add real detail.
        var cardBytes = new FileInfo(output).Length;
        var plainBytes = new FileInfo(plain).Length;
        Assert.True(cardBytes > 3 * plainBytes, $"Card {cardBytes} B vs. plain background {plainBytes} B.");
    }

    [FfmpegFact]
    public async Task GenerateAsync_FfmpegError_ThrowsWithoutWritingOutput()
    {
        var output = _temp.Combine("s01.png");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new FfmpegPlaceholderGenerator(FfmpegFactAttribute.Tools).GenerateAsync(Card(1080, 1920) with { Background = "#GGGGGG" }, output, CancellationToken.None));

        Assert.StartsWith("ffmpeg không vẽ được placeholder:", ex.Message);
        Assert.False(File.Exists(output));
    }

    private static PlaceholderCard Card(int width, int height) => new()
    {
        Width = width,
        Height = height,
        Background = "#FFF8E7",
        AccentColor = "#FF6B35",
        InkColor = "#1E1E1E",
        Heading = "s01 · HOOK",
        Subheading = "Cận cảnh {zoom} \\ phòng trọ nhỏ",
        Body = "Long nhìn điện thoại, mặt tái mét khi thấy số dư tài khoản.",
        Details = ["Long: sốc, cầm điện thoại", "Thoại: “Ủa... lương mới về hôm qua mà?”"],
        Footer = "PLACEHOLDER — thay bằng assets/images/s01.png",
        TitleFontFamily = "Be Vietnam Pro Black",
        BodyFontFamily = "Be Vietnam Pro SemiBold",
        FontFiles = [BrandFont("BeVietnamPro-Black.ttf"), BrandFont("BeVietnamPro-SemiBold.ttf")],
    };

    private static string BrandFont(string fileName) => Path.Combine(RepoPaths.Studio, "brand", "fonts", fileName);
}
