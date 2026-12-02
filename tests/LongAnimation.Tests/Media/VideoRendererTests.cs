using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Media;

/// <summary>
/// <see cref="VideoRenderer"/> on <see cref="TestData.Timeline"/>: input checks without ffmpeg, then real renders
/// (ultrafast preset) of generated media.
/// </summary>
public sealed class VideoRendererTests : IDisposable
{
    private const string WorkFolder = ".work-test-timeline";

    private static readonly FfmpegTools MissingTools = new("missing-ffmpeg", "missing-ffprobe");
    private static readonly RenderOptions Fast = new() { Preset = "ultrafast" };

    private static readonly string[] TimelineFiles =
        ["assets/fonts/caption.ttf", "assets/images/s1.png", "assets/voice/s1-1.wav", "assets/images/s2.png"];

    private readonly TempDirectory _temp = new("render");

    public void Dispose() => _temp.Dispose();

    private string TimelinePath => _temp.Combine("timeline.json");

    private string OutputDirectory => _temp.Combine("output");

    [Fact]
    public void DefaultOutputPath_IsOutputFolderNextToTimeline()
    {
        var path = VideoRenderer.DefaultOutputPath(TestData.Timeline(), Path.Combine("stories", "ep01", "timeline.json"));

        Assert.Equal(Path.GetFullPath(Path.Combine("stories", "ep01", "output", "test-timeline.mp4")), path);
    }

    [Theory]
    [InlineData("turbo", 18, "Preset x264 không hợp lệ: 'turbo' (dùng: ultrafast, superfast")]
    [InlineData("medium", -1, "CRF phải trong khoảng 0–51 (nhận -1).")]
    [InlineData("medium", 52, "CRF phải trong khoảng 0–51 (nhận 52).")]
    public async Task InvalidOptions_ThrowBeforeTouchingDisk(string preset, int crf, string expected)
    {
        WriteDummyFiles();

        var ex = await Assert.ThrowsAsync<RenderException>(() => Render(MissingTools, TestData.Timeline(), new RenderOptions { Preset = preset, Crf = crf }));

        Assert.StartsWith(expected, ex.Message);
        Assert.Null(ex.WorkDirectory);
        Assert.False(Directory.Exists(OutputDirectory));
    }

    [Theory]
    [InlineData("assets/images/s1.png", "img_s1")]
    [InlineData("assets/images/s2.png", "img_s2")]
    [InlineData("assets/voice/s1-1.wav", "voice_s1_1")]
    [InlineData("assets/fonts/caption.ttf", "font_caption")]
    public async Task MissingAssetFile_ThrowsBeforeTouchingDisk(string missing, string assetId)
    {
        WriteDummyFiles(except: missing);

        var ex = await Assert.ThrowsAsync<RenderException>(() => Render(MissingTools, TestData.Timeline()));

        Assert.Equal($"Thiếu file của asset '{assetId}': {missing}", ex.Message);
        Assert.Null(ex.WorkDirectory);
        Assert.False(Directory.Exists(OutputDirectory));
    }

    [Theory]
    [InlineData("visual-unknown", "Scene 's1': không có asset 'ghost'.")]
    [InlineData("visual-audio", "Scene 's1': asset 'voice_s1_1' không phải ảnh hoặc video.")]
    [InlineData("voice-unknown", "Scene 's1': không có asset 'ghost'.")]
    [InlineData("voice-image", "Scene 's1': asset 'img_s2' không phải âm thanh.")]
    [InlineData("music-font", "Nhạc nền: asset 'font_caption' không phải âm thanh.")]
    public async Task WrongAssetReference_ThrowsBeforeTouchingDisk(string defect, string expected)
    {
        WriteDummyFiles();

        var ex = await Assert.ThrowsAsync<RenderException>(() => Render(MissingTools, WithDefect(TestData.Timeline(), defect)));

        Assert.Equal(expected, ex.Message);
        Assert.False(Directory.Exists(OutputDirectory));
    }

    [Fact]
    public async Task FfmpegCannotStart_KeepsPreparedWorkDirectory()
    {
        WriteDummyFiles();

        var ex = await Assert.ThrowsAsync<RenderException>(() => Render(MissingTools, TestData.Timeline()));

        var work = Path.Combine(OutputDirectory, WorkFolder);
        Assert.StartsWith("Không chạy được 'missing-ffmpeg'", ex.Message);
        Assert.Equal(work, ex.WorkDirectory);
        Assert.True(File.Exists(Path.Combine(work, VideoRenderer.SubtitleFileName)));
        Assert.True(File.Exists(Path.Combine(work, VideoRenderer.FontsDirectoryName, "caption.ttf")));
        Assert.True(File.Exists(Path.Combine(work, VideoRenderer.AudioGraphFileName)));
        Assert.Empty(Directory.EnumerateFiles(OutputDirectory, "*.mp4"));
    }

    [FfmpegFact]
    public async Task RenderAsync_CaptionedVoiceTimeline_WritesVerifiedVideoAndCleansUp()
    {
        await CreateMediaAsync();
        var progress = new ProgressRecorder();

        var result = await Render(FfmpegFactAttribute.Tools, TestData.Timeline(), Fast, progress);

        Assert.Equal(Path.Combine(OutputDirectory, "test-timeline.mp4"), result.OutputPath);
        Assert.Equal((1080, 1920, 30, 120), (result.Width, result.Height, result.Fps, result.TotalFrames));
        Assert.Equal(4.0, result.DurationSeconds, 6);
        Assert.Empty(result.Warnings);
        Assert.Null(result.WorkDirectory);
        Assert.Equal(result.OutputPath, Assert.Single(Directory.EnumerateFileSystemEntries(OutputDirectory)));

        var loudness = Assert.IsType<LoudnessReport>(result.Loudness);
        Assert.True(loudness.Plan.GainDb > 0, $"A quiet tone needs positive gain (got {loudness.Plan.GainDb} dB).");
        Assert.False(loudness.Plan.UsesLimiter);
        var measured = Assert.IsType<LoudnormMeasurement>(loudness.Output);
        Assert.InRange(measured.InputI, -15, -13);
        Assert.InRange(measured.InputTp, -60, -1.5);

        var events = progress.Events;
        var stages = events.Where((e, i) => i == 0 || events[i - 1].Stage != e.Stage).Select(e => e.Stage);
        Assert.Equal(new[] { RenderStage.Prepare, RenderStage.AudioMix, RenderStage.Loudness, RenderStage.Video, RenderStage.Verify }, stages);
        var fractions = events.Where(e => e.Stage == RenderStage.Video).Select(e => e.Fraction ?? -1).ToList();
        Assert.All(fractions, f => Assert.InRange(f, 0.0, 1.0));
        Assert.Equal(1.0, fractions[^1]);

        var info = await Probe(result.OutputPath);
        Assert.True(info.HasVideo);
        Assert.True(info.HasAudio);
        Assert.InRange(info.DurationMs ?? 0, 3950, 4150);
    }

    [FfmpegFact]
    public async Task RenderAsync_ClipMotionSfxAndLoopedMusic_KeepsWorkFiles()
    {
        await CreateMediaAsync();
        _temp.CreateDirectory("assets/clips");
        _temp.CreateDirectory("assets/sfx");
        _temp.CreateDirectory("assets/music");
        await MediaFactory.RunAsync(
            "-f", "lavfi", "-i", "testsrc2=s=720x720:r=30:d=1",
            "-f", "lavfi", "-i", "sine=frequency=1200:sample_rate=48000:duration=0.2",
            "-f", "lavfi", "-i", "sine=frequency=220:sample_rate=44100:duration=1",
            "-map", "0:v", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", _temp.Combine("assets/clips/s2.mp4"),
            "-map", "1:a", _temp.Combine("assets/sfx/pop.wav"),
            "-map", "2:a", _temp.Combine("assets/music/bed.wav"));
        var output = _temp.Combine("renders/ep01.mp4");

        var result = await Render(FfmpegFactAttribute.Tools, RichTimeline(), Fast with { OutputPath = output, KeepWork = true });

        Assert.Equal(output, result.OutputPath);
        Assert.Equal(120, result.TotalFrames);
        Assert.Empty(result.Warnings);
        Assert.NotNull(result.Loudness?.Output);
        var work = _temp.Combine("renders/" + WorkFolder);
        Assert.Equal(work, result.WorkDirectory);
        foreach (var file in new[] { VideoRenderer.SubtitleFileName, VideoRenderer.MixFileName, VideoRenderer.AudioGraphFileName, VideoRenderer.VideoGraphFileName })
        {
            Assert.True(File.Exists(Path.Combine(work, file)), $"Missing {file} in the work directory.");
        }

        Assert.True(File.Exists(Path.Combine(work, VideoRenderer.FontsDirectoryName, "caption.ttf")));
        var mix = await Probe(Path.Combine(work, VideoRenderer.MixFileName));
        Assert.InRange(mix.DurationMs ?? 0, 3980, 4020);

        var info = await Probe(output);
        Assert.Equal(1080, info.Width);
        Assert.Equal(1920, info.Height);
        Assert.True(info.HasAudio);
    }

    [FfmpegFact]
    public async Task RenderAsync_CorruptVoice_FailsInAudioMixAndKeepsWorkDirectory()
    {
        await CreateMediaAsync();
        _temp.WriteText("assets/voice/s1-1.wav", "this is not audio");

        var ex = await Assert.ThrowsAsync<RenderException>(() => Render(FfmpegFactAttribute.Tools, TestData.Timeline(), Fast));

        var work = Path.Combine(OutputDirectory, WorkFolder);
        Assert.StartsWith("Trộn âm thanh thất bại (ffmpeg mã ", ex.Message);
        Assert.Equal(work, ex.WorkDirectory);
        Assert.True(File.Exists(Path.Combine(work, VideoRenderer.AudioGraphFileName)));
        Assert.Empty(Directory.EnumerateFiles(OutputDirectory, "*.mp4"));
    }

    [FfmpegFact]
    public async Task RenderAsync_Canceled_StopsFfmpegWithoutOutput()
    {
        await CreateMediaAsync();
        using var cancellation = new CancellationTokenSource();
        var progress = new ProgressRecorder(e =>
        {
            if (e.Stage == RenderStage.Loudness)
            {
                cancellation.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Render(FfmpegFactAttribute.Tools, TestData.Timeline(), Fast, progress, cancellation.Token));

        Assert.Empty(Directory.EnumerateFiles(OutputDirectory, "*.mp4"));
    }

    /// <summary>
    /// s1 keeps its image (now with a slow zoom), voice and caption; s2 shows a 1 s square clip letterboxed (padded
    /// to 2 s) with a short SFX; quiet music (shorter than the video, so it loops) runs under everything.
    /// </summary>
    private static Timeline RichTimeline()
    {
        var timeline = TestData.Timeline();
        var (s1, s2) = (timeline.Scenes[0], timeline.Scenes[1]);
        return timeline with
        {
            Assets =
            [
                .. timeline.Assets.Where(a => a.Id != "img_s2"),
                new TimelineAsset { Id = "clip_s2", Type = AssetType.Video, Path = "assets/clips/s2.mp4", DurationMs = 1000 },
                new TimelineAsset { Id = "sfx_pop", Type = AssetType.Audio, Path = "assets/sfx/pop.wav", DurationMs = 200 },
                new TimelineAsset { Id = "music_bed", Type = AssetType.Audio, Path = "assets/music/bed.wav", DurationMs = 1000 },
            ],
            Scenes =
            [
                s1 with { Visual = s1.Visual with { Motion = TestData.Motion(1, 0.5, 0.5, 1.12, 0.45, 0.5) } },
                s2 with
                {
                    Visual = new TimelineVisual { AssetId = "clip_s2", Fit = VisualFit.Contain },
                    Sfx = [new AudioClip { AssetId = "sfx_pop", StartMs = 300, GainDb = -6 }],
                },
            ],
            Music = [new MusicCue { AssetId = "music_bed", StartMs = 0, EndMs = 4000, GainDb = -20, FadeInMs = 500, FadeOutMs = 1200, Loop = true }],
        };
    }

    private static Timeline WithDefect(Timeline timeline, string defect)
    {
        var s1 = timeline.Scenes[0];
        var scene = defect switch
        {
            "visual-unknown" => s1 with { Visual = s1.Visual with { AssetId = "ghost" } },
            "visual-audio" => s1 with { Visual = s1.Visual with { AssetId = "voice_s1_1" } },
            "voice-unknown" => s1 with { Voice = [new AudioClip { AssetId = "ghost", StartMs = 0 }] },
            "voice-image" => s1 with { Voice = [new AudioClip { AssetId = "img_s2", StartMs = 0 }] },
            _ => s1,
        };
        IReadOnlyList<MusicCue> music = defect == "music-font"
            ? [new MusicCue { AssetId = "font_caption", StartMs = 0, EndMs = 4000, GainDb = -20, FadeInMs = 0, FadeOutMs = 0, Loop = false }]
            : timeline.Music;
        return timeline with { Scenes = [scene, .. timeline.Scenes.Skip(1)], Music = music };
    }

    /// <summary>Placeholder bytes for the input checks, which never decode media.</summary>
    private void WriteDummyFiles(string? except = null)
    {
        foreach (var file in TimelineFiles.Where(f => f != except))
        {
            _temp.WriteBytes(file, [0, 1, 2, 3]);
        }
    }

    /// <summary>Real media for <see cref="TestData.Timeline"/>: two 1080×1920 images, a 1.5 s voice tone and the brand caption font.</summary>
    private async Task CreateMediaAsync()
    {
        foreach (var folder in new[] { "assets/fonts", "assets/images", "assets/voice" })
        {
            _temp.CreateDirectory(folder);
        }

        File.Copy(RepoPaths.CaptionFont, _temp.Combine("assets/fonts/caption.ttf"));
        await MediaFactory.RunAsync(
            "-f", "lavfi", "-i", "color=c=0x3A7BD5:s=1080x1920:d=1",
            "-f", "lavfi", "-i", "color=c=0xF4A259:s=1080x1920:d=1",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=1.5",
            "-map", "0:v", "-frames:v", "1", "-update", "1", _temp.Combine("assets/images/s1.png"),
            "-map", "1:v", "-frames:v", "1", "-update", "1", _temp.Combine("assets/images/s2.png"),
            "-map", "2:a", _temp.Combine("assets/voice/s1-1.wav"));
    }

    private Task<RenderResult> Render(
        FfmpegTools tools,
        Timeline timeline,
        RenderOptions? options = null,
        IProgress<RenderProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        new VideoRenderer(tools).RenderAsync(timeline, TimelinePath, options ?? Fast, progress, cancellationToken);

    private static Task<MediaInfo> Probe(string path) =>
        new FfprobeMediaProbe(FfmpegFactAttribute.Tools).ProbeAsync(path, CancellationToken.None);

    /// <summary>Synchronous <see cref="IProgress{T}"/> (unlike <see cref="Progress{T}"/>, which posts callbacks out of order).</summary>
    private sealed class ProgressRecorder(Action<RenderProgress>? onReport = null) : IProgress<RenderProgress>
    {
        private readonly Lock _gate = new();
        private readonly List<RenderProgress> _events = [];

        public IReadOnlyList<RenderProgress> Events
        {
            get
            {
                lock (_gate)
                {
                    return [.. _events];
                }
            }
        }

        public void Report(RenderProgress value)
        {
            lock (_gate)
            {
                _events.Add(value);
            }

            onReport?.Invoke(value);
        }
    }
}
