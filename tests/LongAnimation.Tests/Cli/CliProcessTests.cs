using LongAnimation.Core.Json;
using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;
using LongAnimation.Core.Validation;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Cli;

/// <summary>Runs the real <c>longanim</c> executable: help, exit codes, validation and the produce pipeline.</summary>
public sealed class CliProcessTests : IDisposable
{
    private const string StoryPath = "stories/ep01/story.json";

    private readonly TempDirectory _temp = new("cli");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task NoArguments_PrintsGeneralHelp_ReturnsUsage()
    {
        var output = (await CliRunner.RunAsync(_temp.Root)).AssertExit(2);

        Assert.Contains("Cách dùng: longanim <lệnh> [tham số]", output);
    }

    [Theory]
    [InlineData("help")]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("/?")]
    public async Task HelpAlias_PrintsGeneralHelp_ReturnsOk(string alias)
    {
        var output = (await CliRunner.RunAsync(_temp.Root, alias)).AssertExit(0);

        Assert.Contains("Mã thoát: 0 thành công", output);
    }

    [Fact]
    public async Task HelpTopic_PrintsCommandHelp_ReturnsOk()
    {
        var output = (await CliRunner.RunAsync(_temp.Root, "help", "render")).AssertExit(0);

        Assert.StartsWith("longanim render <timeline.json>", output);
        Assert.Contains("--crf <0-51>", output);
    }

    [Fact]
    public async Task HelpUnknownTopic_ReturnsUsage()
    {
        var output = (await CliRunner.RunAsync(_temp.Root, "help", "nope")).AssertExit(2);

        Assert.Contains("Không có lệnh 'nope'.", output);
    }

    [Fact]
    public async Task UnknownCommand_ReturnsUsage()
    {
        var output = (await CliRunner.RunAsync(_temp.Root, "nope")).AssertExit(2);

        Assert.Contains("Lệnh không hợp lệ: 'nope'. Xem: longanim help", output);
    }

    [Theory]
    [InlineData("render /?")]
    [InlineData("validate --help")]
    [InlineData("produce story.json -h")]
    public async Task CommandHelpFlag_PrintsCommandHelp_ReturnsOk(string commandLine)
    {
        var arguments = commandLine.Split(' ');

        var output = (await CliRunner.RunAsync(_temp.Root, arguments)).AssertExit(0);

        Assert.StartsWith($"longanim {arguments[0]} ", output);
    }

    [Theory]
    [InlineData("render", "Thiếu <timeline.json>.")]
    [InlineData("validate --bogus", "Lệnh 'validate' không có tham số --bogus.")]
    [InlineData("render timeline.json --crf 99", "--crf phải là số nguyên từ 0 đến 51 (nhận '99').")]
    [InlineData("produce story.json --preset turbo", "--preset phải là một trong: ultrafast, superfast")]
    public async Task UsageError_PrintsMessageAndHint_ReturnsUsage(string commandLine, string message)
    {
        var arguments = commandLine.Split(' ');

        var output = (await CliRunner.RunAsync(_temp.Root, arguments)).AssertExit(2);

        Assert.Contains(message, output);
        Assert.Contains($"Xem: longanim help {arguments[0]}", output);
    }

    [Fact]
    public async Task Validate_CleanStudio_ReturnsOk()
    {
        using var studio = CreateStudio();

        var output = (await CliRunner.RunAsync(studio.Root, "validate")).AssertExit(0);

        Assert.Contains("Đã kiểm tra 3 tài liệu: 0 lỗi, 0 cảnh báo.", output);
    }

    [Fact]
    public async Task Validate_StoryError_ListsIssue_ReturnsFailed()
    {
        var story = TestData.CleanStory();
        using var studio = CreateStudio(story with { Scenes = [story.Scenes[0] with { Motion = "spin" }, .. story.Scenes.Skip(1)] });

        var output = (await CliRunner.RunAsync(studio.Root, "validate", StoryPath)).AssertExit(1);

        Assert.Contains("STORY_UNKNOWN_MOTION /scenes/0/motion", output);
        Assert.Contains(": 1 lỗi, 0 cảnh báo.", output);
    }

    [Fact]
    public async Task Validate_MissingReferenceImage_FailsUnlessFileCheckIsDisabled()
    {
        using var studio = CreateStudio(writeReferenceImage: false);

        var failed = (await CliRunner.RunAsync(studio.Root, "validate")).AssertExit(1);
        var skipped = (await CliRunner.RunAsync(studio.Root, "validate", "--no-file-check")).AssertExit(0);

        Assert.Contains("FILE_MISSING /referenceImages/0/path", failed);
        Assert.DoesNotContain("FILE_MISSING", skipped);
    }

    [Fact]
    public async Task Prompts_ValidStory_WritesPromptFiles()
    {
        using var studio = CreateStudio();

        var output = (await CliRunner.RunAsync(studio.Root, "prompts", StoryPath)).AssertExit(0);

        Assert.Contains("5 ảnh cần vẽ, 1 dòng thoại cần thu.", output);
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/prompts.md")));
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/prompts.json")));
    }

    [Fact]
    public async Task Prompts_BrokenStory_ReturnsFailedWithoutWritingFiles()
    {
        using var studio = CreateStudio();
        studio.Temp.WriteText(StoryPath, "{ \"id\": ");

        var output = (await CliRunner.RunAsync(studio.Root, "prompts", StoryPath)).AssertExit(1);

        Assert.Contains("JSON_PARSE", output);
        Assert.Contains("Story chưa hợp lệ", output);
        Assert.False(File.Exists(studio.Temp.Combine("stories/ep01/prompts.md")));
    }

    [FfmpegFact]
    public async Task BuildTimeline_MissingVisualsWithoutPlaceholders_ReturnsFailed()
    {
        using var studio = CreateStudio();

        var output = (await CliRunner.RunAsync(studio.Root, "build-timeline", StoryPath)).AssertExit(1);

        Assert.Contains("BUILD_MISSING_VISUAL", output);
        Assert.Contains("Không dựng được timeline", output);
        Assert.False(File.Exists(studio.Temp.Combine("stories/ep01/timeline.json")));
    }

    [FfmpegFact]
    public async Task Produce_ShortStoryWithPlaceholders_WritesVerifiedVideo()
    {
        var brand = TestData.Brand();
        using var studio = CreateStudio(ShortStory(), brand with { Video = brand.Video with { MinDurationSec = 5 } });
        UseRealBrandMedia(studio);
        await MediaFactory.ToneAsync(studio.Temp.Combine("stories/ep01/assets/voice/s01-1.wav"), 1.6);

        var output = (await CliRunner.RunAsync(studio.Root, "produce", StoryPath, "--placeholders", "--preset", "ultrafast", "--out", "out/short.mp4"))
            .AssertExit(0);

        Assert.Contains("Giọng đã thu: 1/1 dòng", output);
        Assert.Contains("Placeholder: s01, s02, s03", output);
        Assert.Contains("Đã xuất", output);

        var report = new ValidationReport();
        var timeline = new StudioValidator(report, checkFiles: true).ValidateTimeline(studio.Temp.Combine("stories/ep01/timeline.json"));
        Assert.False(report.HasErrors, report.Describe());
        Assert.NotNull(timeline);
        Assert.Equal(new[] { "s01", "s02", "s03" }, timeline.Scenes.Select(s => s.Id));
        Assert.Equal(new[] { 2100, 3000, 2500 }, timeline.Scenes.Select(s => s.DurationMs));
        Assert.Contains(timeline.Assets, a => a.Path == "assets/sfx/pop.wav");

        var video = await new FfprobeMediaProbe(FfmpegFactAttribute.Tools).ProbeAsync(studio.Temp.Combine("out/short.mp4"), CancellationToken.None);
        Assert.True(video.HasVideo);
        Assert.True(video.HasAudio);
        Assert.Equal(1080, video.Width);
        Assert.Equal(1920, video.Height);
        Assert.InRange(video.DurationMs ?? 0, 7550, 7750);
    }

    /// <summary>Three scenes (hook with one recorded line, punchline with text + SFX, CTA): 2.1 + 3 + 2.5 s.</summary>
    private static Story ShortStory() => TestData.Story(
            TestData.Scene("s01", Beat.Hook, 2.5, TestData.Line("Ủa... lương mới về hôm qua mà?")),
            TestData.Scene("s02", Beat.Punchline, 3) with { OnScreenText = "Hết tiền", Sfx = [new SceneSfx { Id = "pop", AtSec = 0.4 }] },
            TestData.Scene("s03", Beat.Cta, 2.5))
        with
        {
            Format = new StoryFormat { AspectRatio = "9:16", TargetDurationSec = 8 },
        };

    private static StudioFixture CreateStudio(Story? story = null, Brand? brand = null, bool writeReferenceImage = true)
    {
        var studio = StudioFixture.Create(brand);
        try
        {
            if (writeReferenceImage)
            {
                studio.Temp.WriteBytes("characters/long/refs/front.png", [0x89, 0x50, 0x4E, 0x47]);
            }

            StudioJson.WriteFile(studio.Temp.Combine(StoryPath), story ?? TestData.CleanStory());
            return studio;
        }
        catch
        {
            studio.Dispose();
            throw;
        }
    }

    /// <summary>Replaces the fixture's dummy fonts and SFX with the repository's real files (needed by libass/ffprobe).</summary>
    private static void UseRealBrandMedia(StudioFixture studio)
    {
        var brand = Path.Combine(RepoPaths.Studio, "brand");
        File.Copy(Path.Combine(brand, "fonts", "BeVietnamPro-ExtraBold.ttf"), studio.Temp.Combine("brand/fonts/caption.ttf"), overwrite: true);
        File.Copy(Path.Combine(brand, "fonts", "BeVietnamPro-Black.ttf"), studio.Temp.Combine("brand/fonts/title.ttf"), overwrite: true);
        File.Copy(Path.Combine(brand, "fonts", "BeVietnamPro-SemiBold.ttf"), studio.Temp.Combine("brand/fonts/body.ttf"), overwrite: true);
        File.Copy(Path.Combine(brand, "audio", "sfx", "pop.wav"), studio.Temp.Combine("brand/audio/sfx/pop.wav"), overwrite: true);
    }
}
