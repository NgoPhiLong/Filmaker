using Filmaker.Core.Json;
using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Core.Text;
using Filmaker.Core.Timelines;
using Filmaker.Core.Validation;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

public sealed class TimelineBuilderTests
{
    private static readonly MediaInfo Voice2000 = new(2000, null, null, false, true);

    [Fact]
    public async Task BuildAsync_ImagesAndVoice_ProducesFrameExactTimelineThatValidates()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.wav");
        scenario.Probe.Overrides["s01-1.wav"] = Voice2000;

        var result = await scenario.BuildAsync(story);

        Issues.AssertNoIssues(scenario.Report);
        Assert.NotNull(result);
        var timeline = result.Timeline;
        Assert.Equal(Path.Combine(scenario.StoryDirectory, "timeline.json"), result.TimelinePath);
        Assert.Equal((1, 1), (result.VoiceLines, result.RecordedVoiceLines));
        Assert.Empty(result.PlaceholderScenes);
        Assert.Equal(("test-story", "test-story", TimelineBuilder.Generator), (timeline.Id, timeline.StoryId, timeline.Generator));
        Assert.Equal(SchemaValidator.SchemaUri(DocumentKind.Timeline), timeline.Schema);
        Assert.Equal(new TimelineCanvas { Width = 1080, Height = 1920, Fps = 30, Background = "#FFF8E7" }, timeline.Canvas);
        Assert.Equal(new TimelineAudio { TargetLufs = -14, TruePeakDb = -1.5, DuckMusicUnderVoice = true, Normalize = true }, timeline.Audio);

        Assert.Equal(new[] { 0, 2500, 9500, 16500, 23500 }, timeline.Scenes.Select(s => s.StartMs).ToArray());
        Assert.Equal(new[] { 2500, 7000, 7000, 7000, 6500 }, timeline.Scenes.Select(s => s.DurationMs).ToArray());
        Assert.Equal(30_000, timeline.DurationMs);
        Assert.Null(timeline.Scenes[0].TransitionIn);
        Assert.All(timeline.Scenes.Skip(1), s => Assert.Equal(new TimelineTransition { Type = TransitionType.Fade, DurationMs = 200 }, s.TransitionIn));

        var brand = scenario.Studio.Library.Brand;
        Assert.Equal(brand.MotionPresets["slow_zoom_in"], timeline.Scenes[0].Visual.Motion);
        Assert.Equal(brand.MotionPresets["pan_right"], timeline.Scenes[1].Visual.Motion);
        Assert.Equal(brand.MotionPresets["slow_zoom_in"], timeline.Scenes[2].Visual.Motion);

        Assert.Equal(
            new[] { "font_caption", "img_s01", "voice_s01_1", "img_s02", "img_s03", "img_s04", "img_s05" },
            timeline.Assets.Select(a => a.Id).ToArray());
        Assert.Equal("assets/images/s01.png", timeline.FindAsset("img_s01")!.Path);
        var voiceAsset = timeline.FindAsset("voice_s01_1")!;
        Assert.Equal(("assets/voice/s01-1.wav", 2000), (voiceAsset.Path, voiceAsset.DurationMs));
        Assert.Equal(new AudioClip { AssetId = "voice_s01_1", StartMs = 150, GainDb = 0 }, Assert.Single(timeline.Scenes[0].Voice));

        var captions = timeline.Scenes[0].Captions;
        Assert.Equal(150, captions[0].StartMs);
        Assert.Equal(2500, captions[^1].EndMs);
        Assert.All(captions, c => Assert.Equal("main", c.StyleId));
        Assert.All(timeline.Scenes.Skip(1), s => Assert.Empty(s.Captions));

        var style = Assert.Single(timeline.CaptionStyles);
        Assert.Equal("main", style.Key);
        Assert.Equal(("Be Vietnam Pro ExtraBold", "font_caption", 64, 160), (style.Value.FontFamily, style.Value.FontAssetId, style.Value.MarginL, style.Value.MarginR));
        Assert.Equal("assets/fonts/caption.ttf", timeline.FindAsset("font_caption")!.Path);
        Assert.True(File.Exists(Path.Combine(scenario.StoryDirectory, "assets", "fonts", "caption.ttf")));
        Assert.Equal(6, scenario.Probe.ProbedPaths.Count);

        var check = new ValidationReport();
        TimelineRules.Check(timeline, scenario.StoryDirectory, check.For("timeline.json"), checkFiles: true);
        Issues.AssertNoIssues(check);
        var reparsed = DocumentLoader.Parse<Timeline>(StudioJson.Serialize(timeline), DocumentKind.Timeline, check.For("timeline.json"));
        Issues.AssertNoIssues(check);
        Assert.Equal(StudioJson.Serialize(timeline), StudioJson.Serialize(reparsed));
    }

    [Fact]
    public async Task BuildAsync_SameInputsTwice_ProducesIdenticalJson()
    {
        using var scenario = new Scenario();
        var story = WithScene(TestData.CleanStory(), 1, s => s with { Sfx = [new SceneSfx { Id = "pop", AtSec = 0.5 }] });
        scenario.AddImages(story);

        var first = await scenario.BuildAsync(story);
        var second = await scenario.BuildAsync(story);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(StudioJson.Serialize(first.Timeline), StudioJson.Serialize(second.Timeline));
    }

    [Fact]
    public async Task BuildAsync_SchemaFolderInStudio_UsesRelativeSchemaReference()
    {
        using var scenario = new Scenario();
        scenario.Studio.Temp.WriteText("schemas/timeline.schema.json", "{}");
        var story = TestData.CleanStory();
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        Assert.Equal("../../schemas/timeline.schema.json", result?.Timeline.Schema);
    }

    [Fact]
    public async Task BuildAsync_VoiceMissing_UsesEstimateAndWarns()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        var issue = Issues.AssertSingle(scenario.Report, "BUILD_VOICE_MISSING", Severity.Warning);
        Assert.Equal("/scenes/0/dialogue", issue.Path);
        Assert.Contains("assets/voice/s01-1.wav", issue.Message, StringComparison.Ordinal);
        Issues.AssertNoErrors(scenario.Report);
        Assert.NotNull(result);
        Assert.Equal((1, 0), (result.VoiceLines, result.RecordedVoiceLines));
        Assert.Equal(150 + 1967 + 350, result.Timeline.Scenes[0].DurationMs);
        Assert.Empty(result.Timeline.Scenes[0].Voice);
        Assert.NotEmpty(result.Timeline.Scenes[0].Captions);
    }

    [Theory]
    [InlineData("s01.mp3", "assets/voice/s01.mp3")]
    [InlineData("s01-1.mp3|s01-1.wav", "assets/voice/s01-1.wav")]
    [InlineData("s01.wav|s01-1.m4a", "assets/voice/s01-1.m4a")]
    public async Task BuildAsync_VoiceFileNames_FollowConventionAndExtensionPriority(string files, string expectedPath)
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        foreach (var file in files.Split('|'))
        {
            scenario.AddFile("assets/voice/" + file);
        }

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal(expectedPath, result.Timeline.FindAsset("voice_s01_1")?.Path);
    }

    [Fact]
    public async Task BuildAsync_MultiLineSceneWithVoiceNamedAfterScene_IgnoresIt()
    {
        using var scenario = new Scenario();
        var story = WithScene(TestData.CleanStory(), 0, s => s with { Dialogue = [TestData.Line("Ủa?"), TestData.Line("Lương đâu?")] });
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01.wav");

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal(0, result.RecordedVoiceLines);
        var issue = Issues.AssertSingle(scenario.Report, "BUILD_VOICE_MISSING", Severity.Warning);
        Assert.Contains("assets/voice/s01-1.wav, assets/voice/s01-2.wav", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_VoiceWithoutAudio_IsErrorAndReturnsNull()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.wav");
        scenario.Probe.Overrides["s01-1.wav"] = new MediaInfo(null, null, null, false, false);

        Assert.Null(await scenario.BuildAsync(story));
        Assert.Equal("/scenes/0/dialogue/0", Issues.AssertSingle(scenario.Report, "BUILD_VOICE_INVALID", Severity.Error).Path);
    }

    [Theory]
    [InlineData(2500, false, false)]
    [InlineData(2501, false, true)]
    [InlineData(7500, false, true)]
    [InlineData(7501, true, true)]
    public async Task BuildAsync_RecordedVoiceLength_WarnsWhenSceneOrHookTooLong(int voiceMs, bool sceneTooLong, bool hookTooLong)
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.wav");
        scenario.Probe.Overrides["s01-1.wav"] = new MediaInfo(voiceMs, null, null, false, true);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal(150 + voiceMs + 350, result.Timeline.Scenes[0].DurationMs);
        Assert.Equal(sceneTooLong, scenario.Report.Issues.Any(i => i.Code == "BUILD_SCENE_TOO_LONG"));
        Assert.Equal(hookTooLong, scenario.Report.Issues.Any(i => i.Code == "BUILD_HOOK_TOO_LONG"));
        Issues.AssertNoErrors(scenario.Report);
    }

    [Fact]
    public async Task BuildAsync_ImageMissingWithoutPlaceholders_IsErrorAndReturnsNull()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        File.Delete(Path.Combine(scenario.StoryDirectory, "assets", "images", "s03.png"));

        Assert.Null(await scenario.BuildAsync(story));
        Assert.Equal("/scenes/2", Issues.AssertSingle(scenario.Report, "BUILD_MISSING_VISUAL", Severity.Error).Path);
    }

    [Fact]
    public async Task BuildAsync_Placeholders_GeneratesCardsForScenesWithoutImagesAndNeverProbesThem()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddFile("assets/images/s02.png");

        var result = await scenario.BuildAsync(story, new TimelineBuildOptions { Placeholders = true });

        Assert.NotNull(result);
        Assert.Equal(new[] { "s01", "s03", "s04", "s05" }, result.PlaceholderScenes);
        Assert.Equal(
            new[] { "s01", "s03", "s04", "s05" }.Select(id => Path.Combine(scenario.StoryDirectory, "assets", "placeholders", id + ".png")).ToArray(),
            scenario.Generator.Calls.Select(c => c.Path).ToArray());
        Assert.Equal(new[] { Path.Combine(scenario.StoryDirectory, "assets", "images", "s02.png") }, scenario.Probe.ProbedPaths);

        var card = scenario.Generator.Calls[0].Card;
        Assert.Equal((1080, 1920, "#FFF8E7", "#E63946"), (card.Width, card.Height, card.Background, card.AccentColor));
        Assert.Equal("S01 · HOOK", card.Heading);
        Assert.EndsWith(" · phòng trọ nhỏ", card.Subheading, StringComparison.Ordinal);
        Assert.Equal("Long nhìn điện thoại", card.Body);
        Assert.Equal(new[] { "Long: Vui" }, card.Details);
        Assert.Contains("assets/images/s01.png", card.Footer, StringComparison.Ordinal);
        Assert.Equal(("Be Vietnam Pro Black", "Be Vietnam Pro SemiBold"), (card.TitleFontFamily, card.BodyFontFamily));
        Assert.Equal(
            new[] { scenario.Studio.Temp.Combine("brand/fonts/title.ttf"), scenario.Studio.Temp.Combine("brand/fonts/body.ttf") },
            card.FontFiles);

        var placeholder = result.Timeline.FindAsset("img_s01")!;
        Assert.Equal(("assets/placeholders/s01.png", AssetSourceKind.Placeholder), (placeholder.Path, placeholder.Source?.Kind));
        Assert.Equal(AssetSourceKind.Manual, result.Timeline.FindAsset("img_s02")?.Source?.Kind);
        Assert.NotNull(result.Timeline.Scenes[0].Visual.Motion);
    }

    [Fact]
    public async Task BuildAsync_PlaceholdersWithoutGenerator_IsError()
    {
        using var scenario = new Scenario(withGenerator: false);

        Assert.Null(await scenario.BuildAsync(TestData.CleanStory(), new TimelineBuildOptions { Placeholders = true }));
        Assert.Equal(5, scenario.Report.Issues.Count(i => i.Code == "BUILD_MISSING_VISUAL" && i.Severity == Severity.Error));
    }

    [Fact]
    public async Task BuildAsync_PlaceholderGeneratorFails_IsError()
    {
        using var scenario = new Scenario();
        scenario.Generator.Fail = true;
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        File.Delete(Path.Combine(scenario.StoryDirectory, "assets", "images", "s04.png"));

        Assert.Null(await scenario.BuildAsync(story, new TimelineBuildOptions { Placeholders = true }));
        Assert.Equal("/scenes/3", Issues.AssertSingle(scenario.Report, "BUILD_PLACEHOLDER_FAILED", Severity.Error).Path);
    }

    [Fact]
    public async Task BuildAsync_ClipAndImage_PrefersClipAndWarnsAboutLengthAndMotion()
    {
        using var scenario = new Scenario();
        var story = WithScene(TestData.CleanStory(), 1, s => s with { Motion = "pan_right" });
        scenario.AddImages(story);
        scenario.AddFile("assets/clips/s02.mp4");
        scenario.Probe.Overrides["s02.mp4"] = new MediaInfo(5000, 1080, 1920, true, true);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        var visual = result.Timeline.Scenes[1].Visual;
        Assert.Equal("clip_s02", visual.AssetId);
        Assert.Null(visual.Motion);
        var clip = result.Timeline.FindAsset("clip_s02")!;
        Assert.Equal((AssetType.Video, "assets/clips/s02.mp4", 5000), (clip.Type, clip.Path, clip.DurationMs));
        Assert.Null(result.Timeline.FindAsset("img_s02"));
        Assert.Equal("/scenes/1", Issues.AssertSingle(scenario.Report, "BUILD_CLIP_SHORT", Severity.Warning).Path);
        Assert.Equal("/scenes/1/motion", Issues.AssertSingle(scenario.Report, "BUILD_MOTION_IGNORED", Severity.Warning).Path);
    }

    [Fact]
    public async Task BuildAsync_ClipWithoutVideoStream_IsError()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.AddFile("assets/clips/s02.mov");
        scenario.Probe.Overrides["s02.mov"] = new MediaInfo(9000, null, null, false, true);

        Assert.Null(await scenario.BuildAsync(story));
        Assert.Equal("/scenes/1", Issues.AssertSingle(scenario.Report, "BUILD_VISUAL_INVALID", Severity.Error).Path);
    }

    [Theory]
    [InlineData(1080, 1920, null)]
    [InlineData(2160, 3840, null)]
    [InlineData(1024, 1792, null)]
    [InlineData(1920, 1920, "BUILD_IMAGE_ASPECT")]
    [InlineData(540, 960, "BUILD_IMAGE_LOW_RES")]
    public async Task BuildAsync_ImageSize_WarnsOnWrongAspectOrLowResolution(int width, int height, string? expectedWarning)
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.wav");
        scenario.Probe.Overrides["s01-1.wav"] = Voice2000;
        scenario.Probe.Overrides["s03.png"] = new MediaInfo(null, width, height, true, false);

        Assert.NotNull(await scenario.BuildAsync(story));

        if (expectedWarning is null)
        {
            Issues.AssertNoIssues(scenario.Report);
        }
        else
        {
            Assert.Equal("/scenes/2", Issues.AssertSingle(scenario.Report, expectedWarning, Severity.Warning).Path);
            Assert.Single(scenario.Report.Issues);
        }
    }

    [Fact]
    public async Task BuildAsync_ProbeFails_IsErrorAndReturnsNull()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.Probe.FailWhen = path => path.EndsWith("s03.png", StringComparison.Ordinal);

        Assert.Null(await scenario.BuildAsync(story));
        Assert.Equal("/scenes/2", Issues.AssertSingle(scenario.Report, "BUILD_PROBE_FAILED", Severity.Error).Path);
    }

    [Fact]
    public async Task BuildAsync_CutAndShortScenes_AdjustTransitions()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            Transitions = new Dictionary<string, TransitionPreset>(brand.Transitions) { ["slow_fade"] = new TransitionPreset { Type = TransitionType.Fade, DurationMs = 2000 } },
        };
        using var scenario = new Scenario(brand);
        var story = TestData.CleanStory();
        story = WithScene(story, 1, s => s with { TransitionIn = "slow_fade" });
        story = WithScene(story, 2, s => s with { TransitionIn = "cut" });
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.wav");
        scenario.Probe.Overrides["s01-1.wav"] = Voice2000;

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal(new TimelineTransition { Type = TransitionType.Fade, DurationMs = 1250 }, result.Timeline.Scenes[1].TransitionIn);
        Assert.Null(result.Timeline.Scenes[2].TransitionIn);
        Assert.Equal(200, result.Timeline.Scenes[3].TransitionIn?.DurationMs);
        Assert.Equal("/scenes/1/transitionIn", Issues.AssertSingle(scenario.Report, "BUILD_TRANSITION_SHORTENED", Severity.Warning).Path);
        Assert.Single(scenario.Report.Issues);
    }

    [Fact]
    public async Task BuildAsync_Sfx_CopiesLibraryFileOnceAndClampsLateCues()
    {
        using var scenario = new Scenario();
        var story = WithScene(TestData.CleanStory(), 1, s => s with
        {
            Sfx =
            [
                new SceneSfx { Id = "pop", AtSec = 0.5 },
                new SceneSfx { Id = "record_scratch", AtSec = 1 },
                new SceneSfx { Id = "pop", AtSec = 7.5, GainDb = 3 },
            ],
        });
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal(
            new[] { new AudioClip { AssetId = "sfx_pop", StartMs = 500, GainDb = -6 }, new AudioClip { AssetId = "sfx_pop", StartMs = 6999, GainDb = -3 } },
            result.Timeline.Scenes[1].Sfx);
        var asset = Assert.Single(result.Timeline.Assets, a => a.Id.StartsWith("sfx_", StringComparison.Ordinal));
        Assert.Equal(("assets/sfx/pop.wav", AssetSourceKind.Library, "Tiếng pop"), (asset.Path, asset.Source?.Kind, asset.Source?.Notes));
        Assert.True(File.Exists(Path.Combine(scenario.StoryDirectory, "assets", "sfx", "pop.wav")));
        Assert.Equal("/scenes/1/sfx/2/atSec", Issues.AssertSingle(scenario.Report, "BUILD_SFX_CLAMPED", Severity.Warning).Path);
    }

    [Fact]
    public async Task BuildAsync_OnScreenText_AddsFullSceneTitleCaptionAndItsFont()
    {
        using var scenario = new Scenario();
        var story = WithScene(TestData.CleanStory(), 1, s => s with { OnScreenText = "Lương về rồi!" });
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal(
            new Caption { Text = "Lương về rồi!", StartMs = 0, EndMs = 7000, StyleId = "title" },
            Assert.Single(result.Timeline.Scenes[1].Captions));
        Assert.Equal(new[] { "main", "title" }, result.Timeline.CaptionStyles.Keys.ToArray());
        Assert.Equal(("font_title", true), (result.Timeline.CaptionStyles["title"].FontAssetId, result.Timeline.CaptionStyles["title"].Uppercase));
        Assert.Equal(new[] { "font_caption", "font_title" }, result.Timeline.Assets.Take(2).Select(a => a.Id).ToArray());
        Issues.AssertLacks(scenario.Report, "BUILD_TEXT_TOO_LONG");
    }

    [Fact]
    public async Task BuildAsync_OnScreenTextNeedingTooManyLines_Warns()
    {
        using var scenario = new Scenario();
        var story = WithScene(TestData.CleanStory(), 1, s => s with { OnScreenText = "Một hai ba bốn năm sáu bảy tám chín mười mười một mười hai mười ba" });
        scenario.AddImages(story);

        Assert.NotNull(await scenario.BuildAsync(story));
        Assert.Equal("/scenes/1/onScreenText", Issues.AssertSingle(scenario.Report, "BUILD_TEXT_TOO_LONG", Severity.Warning).Path);
    }

    [Fact]
    public async Task BuildAsync_BrandFontFileMissing_IsErrorAndReturnsNull()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        File.Delete(scenario.Studio.Temp.Combine("brand/fonts/caption.ttf"));

        Assert.Null(await scenario.BuildAsync(story));
        Assert.Equal("/captionStyles/main", Issues.AssertSingle(scenario.Report, "BUILD_FILE_MISSING", Severity.Error).Path);
    }

    [Theory]
    [InlineData(60_000, false)]
    [InlineData(1500, true)]
    public async Task BuildAsync_MusicFileOption_CopiesWithSafeNameAndLoopsWhenShort(int musicMs, bool loop)
    {
        using var scenario = new Scenario();
        using var temp = new TempDirectory("music");
        var file = temp.WriteBytes("Nhạc Vui.mp3", [1, 2, 3]);
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.Probe.Overrides["Nhac-Vui.mp3"] = new MediaInfo(musicMs, null, null, false, true);

        var result = await scenario.BuildAsync(story, new TimelineBuildOptions { MusicFile = file });

        Assert.NotNull(result);
        var asset = result.Timeline.FindAsset("music")!;
        Assert.Equal(("assets/music/Nhac-Vui.mp3", musicMs), (asset.Path, asset.DurationMs));
        Assert.True(File.Exists(Path.Combine(scenario.StoryDirectory, "assets", "music", "Nhac-Vui.mp3")));
        Assert.Equal(
            new MusicCue { AssetId = "music", StartMs = 0, EndMs = result.Timeline.DurationMs, GainDb = -20, FadeInMs = 500, FadeOutMs = 1200, Loop = loop },
            Assert.Single(result.Timeline.Music));
        Assert.Equal("music", result.Timeline.Assets[^1].Id);
    }

    [Fact]
    public async Task BuildAsync_MusicFileOptionMissing_IsErrorAndReturnsNull()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory();
        scenario.AddImages(story);

        Assert.Null(await scenario.BuildAsync(story, new TimelineBuildOptions { MusicFile = Path.Combine(TempDirectory.BaseRoot, "no-such-music.mp3") }));
        Issues.AssertSingle(scenario.Report, "BUILD_MUSIC_MISSING", Severity.Error);
    }

    [Fact]
    public async Task BuildAsync_StoryMusicIdWithLibraryFile_UsesBrandMusic()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            Audio = brand.Audio with { MusicLibrary = [new LibraryItem { Id = "light_comedy", Description = "Nhạc hài nhẹ", File = "audio/music/light.mp3", License = "CC0" }] },
        };
        using var scenario = new Scenario(brand);
        var story = TestData.CleanStory() with { MusicId = "light_comedy" };
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        var asset = result.Timeline.FindAsset("music")!;
        Assert.Equal(("assets/music/light_comedy.mp3", "CC0"), (asset.Path, asset.Source?.License));
        Assert.Single(result.Timeline.Music);
    }

    [Fact]
    public async Task BuildAsync_StoryMusicIdWithoutFile_HasNoMusic()
    {
        using var scenario = new Scenario();
        var story = TestData.CleanStory() with { MusicId = "light_comedy" };
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Empty(result.Timeline.Music);
        Assert.Null(result.Timeline.FindAsset("music"));
        Issues.AssertNoErrors(scenario.Report);
    }

    [Fact]
    public async Task BuildAsync_MusicWithoutAudio_IsError()
    {
        using var scenario = new Scenario();
        using var temp = new TempDirectory("music");
        var file = temp.WriteBytes("bed.mp3", [1]);
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.Probe.Overrides["bed.mp3"] = new MediaInfo(null, null, null, false, false);

        Assert.Null(await scenario.BuildAsync(story, new TimelineBuildOptions { MusicFile = file }));
        Issues.AssertSingle(scenario.Report, "BUILD_AUDIO_INVALID", Severity.Error);
    }

    [Fact]
    public async Task BuildAsync_TotalOutsideBrandRange_Warns()
    {
        using var scenario = new Scenario();
        var story = TestData.Story(TestData.Scene("s01", Beat.Hook, 2.5));
        scenario.AddImages(story);

        var result = await scenario.BuildAsync(story);

        Assert.NotNull(result);
        Assert.Equal("/scenes", Issues.AssertSingle(scenario.Report, "BUILD_DURATION_RANGE", Severity.Warning).Path);
    }

    [Theory]
    [InlineData("match")]
    [InlineData("stale")]
    [InlineData("caption")]
    public async Task BuildAsync_VoiceWordTimings_StartCaptionChunksWhenTheirWordsAreSpoken(string mode)
    {
        const string text = "Hôm qua chín giờ sáng lương về, tối nay đã hết sạch tiền rồi các bạn ạ.";
        const string caption = "Hôm qua 9h sáng lương về, tối nay đã hết sạch tiền rồi!";
        string[] spoken = ["Hôm", "qua", "chín", "giờ", "sáng", "lương", "về", "tối", "nay", "đã", "hết", "sạch", "tiền", "rồi", "các", "bạn", "ạ"];
        using var scenario = new Scenario();
        var line = TestData.Line(text) with { Caption = mode == "caption" ? caption : null };
        var story = WithScene(TestData.CleanStory(), 1, s => s with { Dialogue = [line] });
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.wav");
        scenario.AddFile("assets/voice/s02-1.mp3");
        scenario.Probe.Overrides["s01-1.wav"] = Voice2000;
        scenario.Probe.Overrides["s02-1.mp3"] = new MediaInfo(4500, null, null, false, true);
        var audio = Path.Combine(scenario.StoryDirectory, "assets", "voice", "s02-1.mp3");
        File.WriteAllText(VoiceWords.WordsPathFor(audio), VoiceWords.Serialize(new VoiceWordTimings
        {
            Version = VoiceWordTimings.CurrentVersion,
            Voice = "vi-VN-HoaiMyNeural",
            Rate = "+0%",
            AudioSha256 = mode == "stale" ? "00" : VoiceWords.HashFile(audio),
            Words = spoken.Select((w, i) => new SpokenWord(w, 100 + i * 250, 300 + i * 250)).ToList(),
        }));

        var result = await scenario.BuildAsync(story);

        Issues.AssertNoErrors(scenario.Report);
        var scene = result!.Timeline.Scenes[1];
        var brand = scenario.Studio.Library.Brand;
        var style = brand.CaptionStyles[brand.Defaults.CaptionStyle];
        var chunks = CaptionSplitter.Split(mode == "caption" ? caption : text, style.MaxCharsPerLine, style.MaxLines);
        Assert.True(chunks.Count >= 2);
        Assert.Equal(chunks, scene.Captions.Select(c => c.Text));
        Assert.Equal((150, scene.DurationMs), (scene.Captions[0].StartMs, scene.Captions[^1].EndMs));
        var weights = chunks.Select(c => VietnameseText.VisibleLength(c.Replace('\n', ' '))).ToArray();
        for (var c = 1; c < chunks.Count; c++)
        {
            var share = (double)weights[..c].Sum() / weights.Sum();
            var expected = mode switch
            {
                "match" => 100 + chunks.Take(c).Sum(ch => ch.Split([' ', '\n']).Length) * 250,
                "stale" => (int)Math.Round(4500 * share, MidpointRounding.AwayFromZero),
                _ => 100 + (int)Math.Round((4300 - 100) * share, MidpointRounding.AwayFromZero),
            };
            Assert.Equal(150 + expected, scene.Captions[c].StartMs);
            Assert.Equal(scene.Captions[c].StartMs, scene.Captions[c - 1].EndMs);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildAsync_HighlightStyle_CarriesWordTimingsIntoCaptions(bool highlight)
    {
        var brand = TestData.Brand();
        var styleId = brand.Defaults.CaptionStyle;
        brand = brand with
        {
            CaptionStyles = new Dictionary<string, BrandCaptionStyle>(brand.CaptionStyles)
            {
                [styleId] = brand.CaptionStyles[styleId] with { HighlightColor = highlight ? "#FFD60A" : null },
            },
        };
        using var scenario = new Scenario(brand);
        var story = TestData.CleanStory();
        scenario.AddImages(story);
        scenario.AddFile("assets/voice/s01-1.mp3");
        scenario.Probe.Overrides["s01-1.mp3"] = Voice2000;
        var audio = Path.Combine(scenario.StoryDirectory, "assets", "voice", "s01-1.mp3");
        string[] spoken = ["Ủa", "lương", "mới", "về", "hôm", "qua", "mà"];
        File.WriteAllText(VoiceWords.WordsPathFor(audio), VoiceWords.Serialize(new VoiceWordTimings
        {
            Version = VoiceWordTimings.CurrentVersion,
            Voice = "vi-VN-HoaiMyNeural",
            Rate = "+0%",
            AudioSha256 = VoiceWords.HashFile(audio),
            Words = spoken.Select((w, i) => new SpokenWord(w, 50 + i * 250, 250 + i * 250)).ToList(),
        }));

        var result = await scenario.BuildAsync(story);

        Issues.AssertNoErrors(scenario.Report);
        var timeline = result!.Timeline;
        var caption = Assert.Single(timeline.Scenes[0].Captions);
        Assert.Equal(highlight ? "#FFD60A" : null, timeline.CaptionStyles[styleId].HighlightColor);
        if (!highlight)
        {
            Assert.Null(caption.Words);
            return;
        }

        Assert.Equal(caption.Text.Split([' ', '\n']), caption.Words!.Select(w => w.Text));
        Assert.Equal((200, 400), (caption.Words![0].StartMs, caption.Words[0].EndMs));
        Assert.Equal((1700, 1900), (caption.Words[^1].StartMs, caption.Words[^1].EndMs));
        var report = new ValidationReport();
        TimelineRules.Check(timeline, scenario.StoryDirectory, report.For(null), checkFiles: false);
        Issues.AssertNoIssues(report);
    }

    private static Story WithScene(Story story, int index, Func<StoryScene, StoryScene> change) =>
        story with { Scenes = story.Scenes.Select((s, i) => i == index ? change(s) : s).ToList() };

    private sealed class Scenario : IDisposable
    {
        public Scenario(Brand? brand = null, bool withGenerator = true)
        {
            Studio = StudioFixture.Create(brand);
            StoryDirectory = Studio.Temp.CreateDirectory("stories/ep01");
            Builder = new TimelineBuilder(Probe, withGenerator ? Generator : null);
        }

        public StudioFixture Studio { get; }

        public string StoryDirectory { get; }

        public FakeMediaProbe Probe { get; } = new();

        public FakePlaceholderGenerator Generator { get; } = new();

        public TimelineBuilder Builder { get; }

        public ValidationReport Report { get; } = new();

        public void AddFile(string relativePath) => Studio.Temp.WriteBytes("stories/ep01/" + relativePath, [1, 2, 3]);

        public void AddImages(Story story)
        {
            foreach (var scene in story.Scenes)
            {
                AddFile($"assets/images/{scene.Id}.png");
            }
        }

        public Task<TimelineBuildResult?> BuildAsync(Story story, TimelineBuildOptions? options = null)
        {
            var storyPath = Path.Combine(StoryDirectory, "story.json");
            return Builder.BuildAsync(story, storyPath, Studio.Library, options ?? new TimelineBuildOptions(), Report.For(storyPath), CancellationToken.None);
        }

        public void Dispose() => Studio.Dispose();
    }
}
