using Filmaker.Cli;
using Filmaker.Core.Json;
using Filmaker.Core.Studio;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Cli;

public sealed class StudioCommandRunnerTests
{
    private static readonly string StoryRelativePath = Path.Combine("stories", "ep01", "story.json");

    [Theory]
    [InlineData("validate-studio", "validate")]
    [InlineData("validate-story", "validate")]
    [InlineData("prompts", "prompts")]
    [InlineData("build-timeline", "build-timeline")]
    [InlineData("render", "render")]
    [InlineData("produce", "produce")]
    public void Parse_MapsActionsToCommandsAndTargets(string action, string expectedCommand)
    {
        using var studio = CreateStudio();
        studio.Temp.WriteText(Path.Combine("stories", "ep01", "timeline.json"), """{"id":"test-story"}""");
        var command = StudioCommandRunner.Parse(new(action, StoryRelativePath), new(studio.Root));

        Assert.Equal(expectedCommand, command.Spec.Name);
        Assert.Equal(studio.Temp.Combine(action switch
        {
            "validate-studio" => ".",
            "render" => Path.Combine("stories", "ep01", "timeline.json"),
            _ => StoryRelativePath,
        }), Assert.Single(command.Positionals));
    }

    [Fact]
    public void Parse_StudioValidation_DoesNotRequireStory()
    {
        using var studio = CreateStudio();
        var command = StudioCommandRunner.Parse(new("validate-studio", null, NoFileCheck: true), new(studio.Root));

        Assert.True(command.Has("--no-file-check"));
        Assert.Equal(studio.Root, Assert.Single(command.Positionals));
    }

    [Theory]
    [InlineData("build-timeline")]
    [InlineData("produce")]
    public void Parse_BuildOptions_ResolveMusicRelativeToStory(string action)
    {
        using var studio = CreateStudio();
        var command = StudioCommandRunner.Parse(new(action, StoryRelativePath,
            Placeholders: true, Music: @" assets\music\track.mp3 ", Compose: true), new(studio.Root));

        Assert.True(command.Has("--placeholders"));
        Assert.True(command.Has("--compose"));
        Assert.Equal(studio.Temp.Combine(@"stories\ep01\assets\music\track.mp3"), command.Value("--music"));
    }

    [Theory]
    [InlineData("render", 0)]
    [InlineData("produce", 51)]
    public void Parse_RenderOptions_KeepWorkAndResolveOutputRelativeToStory(string action, int crf)
    {
        using var studio = CreateStudio();
        studio.Temp.WriteText(@"stories\ep01\timeline.json", "{}");
        var command = StudioCommandRunner.Parse(new(action, StoryRelativePath,
            Output: @" output\custom.MP4 ", KeepWork: true, Preset: "ultrafast", Crf: crf), new(studio.Root));

        Assert.Equal(studio.Temp.Combine(@"stories\ep01\output\custom.MP4"), command.Value("--out"));
        Assert.True(command.Has("--keep-work"));
        Assert.Equal("ultrafast", command.Value("--preset"));
        Assert.Equal(crf, command.IntValue("--crf", 0, 51));
    }

    [Fact]
    public void Parse_AbsolutePaths_ArePreserved()
    {
        using var studio = CreateStudio();
        var music = studio.Temp.Combine(@"music\track.mp3");
        var video = studio.Temp.Combine(@"exports\video.mp4");
        var command = StudioCommandRunner.Parse(new("produce", StoryRelativePath, Music: music, Output: video), new(studio.Root));

        Assert.Equal(music, command.Value("--music"));
        Assert.Equal(video, command.Value("--out"));
    }

    [Fact]
    public void Parse_Voice_TargetsStoryAndPassesOverwrite()
    {
        using var studio = CreateStudio();
        var command = StudioCommandRunner.Parse(new("voice", StoryRelativePath, Overwrite: true), new(studio.Root));
        var plain = StudioCommandRunner.Parse(new("voice", StoryRelativePath), new(studio.Root));

        Assert.Equal("voice", command.Spec.Name);
        Assert.Equal(studio.Temp.Combine(StoryRelativePath), Assert.Single(command.Positionals));
        Assert.True(command.Has("--overwrite"));
        Assert.False(plain.Has("--overwrite"));
        Assert.Null(StudioCommandRunner.GetVideoPath(command));
    }

    [Fact]
    public void Parse_DefaultRenderOptions_UseMediumAndCrf18()
    {
        using var studio = CreateStudio();
        var command = StudioCommandRunner.Parse(new("produce", StoryRelativePath), new(studio.Root));

        Assert.Equal("medium", command.Value("--preset"));
        Assert.Equal(18, command.IntValue("--crf", 0, 51));
        Assert.False(command.Has("--out"));
        Assert.False(command.Has("--keep-work"));
    }

    [Theory]
    [InlineData("validate-story")]
    [InlineData("prompts")]
    public void Parse_UnrelatedBuildAndRenderOptions_AreIgnored(string action)
    {
        using var studio = CreateStudio();
        var command = StudioCommandRunner.Parse(new(action, StoryRelativePath,
            NoFileCheck: true, Placeholders: true, Music: "track.mp3", Output: "video.avi",
            KeepWork: true, Preset: "invalid", Crf: -1, Compose: true), new(studio.Root));

        Assert.Equal(action == "validate-story", command.Has("--no-file-check"));
        Assert.False(command.Has("--compose"));
        Assert.False(command.Has("--placeholders"));
        Assert.False(command.Has("--music"));
        Assert.False(command.Has("--out"));
        Assert.False(command.Has("--keep-work"));
        Assert.False(command.Has("--preset"));
        Assert.False(command.Has("--crf"));
    }

    [Fact]
    public void Parse_RenderWithoutTimeline_ReportsRequiredBuildStep()
    {
        using var studio = CreateStudio();
        var exception = Assert.Throws<ArgumentException>(() =>
            StudioCommandRunner.Parse(new("render", StoryRelativePath), new(studio.Root)));

        Assert.Contains("timeline.json", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(@"..\story.json")]
    [InlineData(@"stories\missing\story.json")]
    public void Parse_StoryOutsideCatalog_IsRejected(string? story)
    {
        using var studio = CreateStudio();
        Assert.Throws<ArgumentException>(() =>
            StudioCommandRunner.Parse(new("produce", story), new(studio.Root)));
    }

    [Theory]
    [InlineData("unknown", null, null, 18)]
    [InlineData("produce", "video.avi", null, 18)]
    [InlineData("produce", null, "invalid", 18)]
    [InlineData("produce", null, null, -1)]
    [InlineData("produce", null, null, 52)]
    public void Parse_InvalidActionOrRenderOptions_AreRejected(string action, string? output, string? preset, int crf)
    {
        using var studio = CreateStudio();
        Assert.Throws<ArgumentException>(() => StudioCommandRunner.Parse(
            new(action, StoryRelativePath, Output: output, Preset: preset, Crf: crf), new(studio.Root)));
    }

    [Theory]
    [InlineData("validate-story")]
    [InlineData("prompts")]
    public async Task ExecuteAsync_RunsCommandsDirectly(string action)
    {
        using var studio = CreateStudio();
        using var writer = new StringWriter();
        var command = StudioCommandRunner.Parse(new(action, StoryRelativePath, NoFileCheck: true), new(studio.Root));

        var code = await StudioCommandRunner.ExecuteAsync(command, new(writer, interactive: false), CancellationToken.None);

        Assert.Equal(ExitCodes.Ok, code);
        Assert.NotEmpty(writer.ToString());
        Assert.Null(StudioCommandRunner.GetVideoPath(command));
        if (action == "prompts")
        {
            Assert.Contains("s01", File.ReadAllText(studio.Temp.Combine(@"stories\ep01\prompts.md")));
            Assert.True(File.Exists(studio.Temp.Combine(@"stories\ep01\prompts.json")));
        }
    }

    [Fact]
    public async Task ExecuteAsync_InvalidStory_ReturnsFailureWithLog()
    {
        using var studio = CreateStudio();
        studio.Temp.WriteText(StoryRelativePath, "{ invalid");
        using var writer = new StringWriter();
        var command = StudioCommandRunner.Parse(new("validate-story", StoryRelativePath), new(studio.Root));

        var code = await StudioCommandRunner.ExecuteAsync(command, new(writer, interactive: false), CancellationToken.None);

        Assert.Equal(ExitCodes.Failed, code);
        Assert.NotEmpty(writer.ToString());
    }

    [Fact]
    public async Task ExecuteAsync_AlreadyCancelled_DoesNotWritePrompts()
    {
        using var studio = CreateStudio();
        using var writer = new StringWriter();
        var command = StudioCommandRunner.Parse(new("prompts", StoryRelativePath), new(studio.Root));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StudioCommandRunner.ExecuteAsync(command, new(writer, interactive: false), new CancellationToken(true)));

        Assert.Empty(writer.ToString());
        Assert.False(File.Exists(studio.Temp.Combine(@"stories\ep01\prompts.md")));
    }

    [Theory]
    [InlineData("render", false)]
    [InlineData("render", true)]
    [InlineData("produce", false)]
    [InlineData("produce", true)]
    public void GetVideoPath_ResolvesExistingDefaultOrCustomVideo(string action, bool custom)
    {
        using var studio = CreateStudio();
        studio.Temp.WriteText(@"stories\ep01\timeline.json", """{"id":"test-story"}""");
        var relative = custom ? @"stories\ep01\custom.mp4" : @"stories\ep01\output\test-story.mp4";
        var video = studio.Temp.WriteBytes(relative, [1]);
        var command = StudioCommandRunner.Parse(
            new(action, StoryRelativePath, Output: custom ? "custom.mp4" : null), new(studio.Root));

        Assert.Equal(video, StudioCommandRunner.GetVideoPath(command));
    }

    [Fact]
    public void GetVideoPath_MissingVideo_IsNotReportedAsSuccess()
    {
        using var studio = CreateStudio();
        studio.Temp.WriteText(@"stories\ep01\timeline.json", """{"id":"test-story"}""");
        var command = StudioCommandRunner.Parse(new("produce", StoryRelativePath), new(studio.Root));

        Assert.Throws<IOException>(() => StudioCommandRunner.GetVideoPath(command));
    }

    private static StudioFixture CreateStudio()
    {
        var studio = new StudioFixture();
        studio.Temp.WriteBytes(@"characters\long\refs\front.png", [0x89, 0x50, 0x4e, 0x47]);
        StudioJson.WriteFile(studio.Temp.Combine(StoryRelativePath), TestData.CleanStory());
        return studio;
    }
}
