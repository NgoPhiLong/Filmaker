using Filmaker.Core.Json;
using Filmaker.Core.Models;
using Filmaker.Core.Timelines;
using Filmaker.Core.Validation;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

public sealed class LayeredTimelineTests
{
    [Fact]
    public async Task Build_AlignsCuesToRecordedDialogueAndKeepsLayersSeparate()
    {
        using var studio = new StudioFixture();
        studio.Temp.WriteBytes("visuals/characters/long/poses/holding_cup.png", [1]);
        studio.Temp.WriteBytes("visuals/characters/long/poses/standing.png", [1]);
        studio.Temp.WriteBytes("stories/ep01/assets/voice/s01-1.wav", [1]);
        studio.Temp.WriteBytes("stories/ep01/assets/voice/s01-2.wav", [1]);
        studio.Temp.WriteBytes("stories/ep01/assets/layered/prop.png", [1]);
        var scene = TestData.Scene("s01", Beat.Hook, 3,
            TestData.Line("Câu đầu."), TestData.Line("Câu tiếp.")) with
        {
            BackgroundId = "plain",
            Characters = [TestData.OnScreen("happy", "holding_cup", StagePosition.Right)],
            Presentation = new ScenePresentation
            {
                Beats = [new PresentationBeat { Line = 2, Pose = "standing" }],
                Elements =
                [
                    new PresentationElement { Text = "Ý thứ hai", Line = 2, X = 0.1, Y = 0.1, Width = 0.8, Height = 0.1 },
                    new PresentationElement { Image = "assets/layered/prop.png", StartMs = 500, EndMs = 1500, X = 0.1, Y = 0.2, Width = 0.3, Height = 0.2 },
                ],
            },
        };
        var story = TestData.Story(scene) with { Presentation = new StoryPresentation() };
        var probe = new FakeMediaProbe();
        probe.Overrides["s01-1.wav"] = new MediaInfo(1000, null, null, false, true);
        probe.Overrides["s01-2.wav"] = new MediaInfo(1700, null, null, false, true);
        var builder = new TimelineBuilder(probe, sceneComposer: new FakeComposer());
        var report = new ValidationReport();
        var storyPath = studio.Temp.Combine("stories/ep01/story.json");

        var result = await builder.BuildAsync(story, storyPath, studio.Library,
            new TimelineBuildOptions { Compose = true, Placeholders = true }, report.For(storyPath), CancellationToken.None);

        Assert.NotNull(result);
        Assert.False(report.HasErrors, string.Join(Environment.NewLine, report.Issues));
        Assert.Equal(15, result.Timeline.Canvas.Fps);
        Assert.Empty(result.PlaceholderScenes);
        var built = Assert.Single(result.Timeline.Scenes);
        Assert.Equal(3400, built.DurationMs);
        Assert.Equal(VisualFit.Contain, built.Visual.Fit);
        Assert.NotNull(built.Overlays);
        Assert.Equal(3, built.Overlays.Count);
        Assert.Equal(("layer_pose_holding_cup", 0, 1350, true),
            (built.Overlays[0].AssetId, built.Overlays[0].StartMs, built.Overlays[0].EndMs, built.Overlays[0].WhiteBackplate));
        Assert.Equal(("layer_pose_standing", 1350, 3400),
            (built.Overlays[1].AssetId, built.Overlays[1].StartMs, built.Overlays[1].EndMs));
        Assert.Equal((500, 1500), (built.Overlays[2].StartMs, built.Overlays[2].EndMs));
        var title = Assert.Single(built.Captions, caption => caption.Placement is not null);
        Assert.Equal((1350, 3400), (title.StartMs, title.EndMs));
        Assert.Equal(0.5, title.Placement!.X, 6);
        Assert.Equal(0.15, title.Placement.Y, 6);
        var check = new ValidationReport();
        TimelineRules.Check(result.Timeline, Path.GetDirectoryName(storyPath)!, check.For("timeline.json"), checkFiles: true);
        Assert.False(check.HasErrors, string.Join(Environment.NewLine, check.Issues));
        Assert.NotNull(DocumentLoader.Parse<Timeline>(StudioJson.Serialize(result.Timeline), DocumentKind.Timeline, check.For("timeline.json")));
        Assert.NotNull(DocumentLoader.Parse<Story>(StudioJson.Serialize(story), DocumentKind.Story, check.For("story.json")));
        Assert.False(check.HasErrors, string.Join(Environment.NewLine, check.Issues));
    }

    [Fact]
    public async Task Build_InvalidManualCueDoesNotSilentlyMoveIt()
    {
        using var studio = new StudioFixture();
        studio.Temp.WriteBytes("visuals/characters/long/poses/holding_cup.png", [1]);
        var scene = TestData.Scene("s01", Beat.Hook, 2, TestData.Line("Một câu.")) with
        {
            BackgroundId = "plain",
            Characters = [TestData.OnScreen("happy", "holding_cup")],
            Presentation = new ScenePresentation { Beats = [new PresentationBeat { Line = 1, StartMs = 60_000 }] },
        };
        var story = TestData.Story(scene) with { Presentation = new StoryPresentation() };
        var report = new ValidationReport();
        var builder = new TimelineBuilder(new FakeMediaProbe(), sceneComposer: new FakeComposer());

        var result = await builder.BuildAsync(story, studio.Temp.Combine("stories/ep01/story.json"),
            studio.Library, new TimelineBuildOptions(), report.For("story.json"), CancellationToken.None);

        Assert.Null(result);
        Issues.AssertHas(report, "BUILD_LAYER_BEAT_RANGE", Severity.Error);
    }

    [Fact]
    public void Check_InvalidLayeredValuesAreReported()
    {
        using var studio = new StudioFixture();
        var scene = TestData.Scene("s01", Beat.Hook, 2, TestData.Line("Một câu.")) with
        {
            Characters = [TestData.OnScreen(), TestData.OnScreen()],
            Presentation = new ScenePresentation
            {
                Beats = [new PresentationBeat { Line = 2, StartMs = -1 }, new PresentationBeat { Line = 2 }],
                Elements = [new PresentationElement { Text = " ", Image = "../bad.png", X = double.NaN, Y = 0, Width = 1, Height = 1, StartMs = -1 }],
            },
        };
        var story = TestData.Story(scene) with { Presentation = new StoryPresentation { Fps = 14 } };
        var report = new ValidationReport();

        StoryRules.Check(story, studio.Library, report.For("story.json"));

        foreach (var code in new[] { "STORY_LAYER_FPS", "STORY_LAYER_CHARACTERS", "STORY_LAYER_LINE",
            "STORY_LAYER_DUPLICATE_BEAT", "STORY_LAYER_RANGE", "STORY_LAYER_ELEMENT_TYPE",
            "STORY_LAYER_TEXT", "STORY_LAYER_PATH", "STORY_LAYER_BOUNDS" })
            Issues.AssertHas(report, code, Severity.Error);
    }

    [Fact]
    public void Check_MultipleCharactersRejectedEvenWithoutScenePresentation()
    {
        using var studio = new StudioFixture();
        var scene = TestData.Scene("s01", Beat.Hook, 2) with { Characters = [TestData.OnScreen(), TestData.OnScreen()] };
        var report = new ValidationReport();

        StoryRules.Check(TestData.Story(scene) with { Presentation = new StoryPresentation() }, studio.Library, report.For("story.json"));

        Issues.AssertHas(report, "STORY_LAYER_CHARACTERS", Severity.Error);
    }

    [Fact]
    public async Task Build_UsesSelectedLayeredFpsAndPreservesLegacyBrandFps()
    {
        using var studio = new StudioFixture();
        studio.Temp.WriteBytes("stories/ep01/assets/images/s01.png", [1]);
        var scene = TestData.Scene("s01", Beat.Hook, 2) with { Characters = [], BackgroundId = "plain" };
        var legacy = TestData.Story(scene);
        var layered = legacy with
        {
            Presentation = new StoryPresentation { Fps = 12, WhiteBackplate = false },
            Scenes = [scene with { Presentation = new ScenePresentation { Background = PresentationBackground.Plain } }],
        };
        var builder = new TimelineBuilder(new FakeMediaProbe(), sceneComposer: new FakeComposer());
        var report = new ValidationReport();
        var storyPath = studio.Temp.Combine("stories/ep01/story.json");

        var oldResult = await builder.BuildAsync(legacy, storyPath, studio.Library, new TimelineBuildOptions(), report.For(storyPath), CancellationToken.None);
        var newResult = await builder.BuildAsync(layered, storyPath, studio.Library, new TimelineBuildOptions(), report.For(storyPath), CancellationToken.None);

        Assert.NotNull(oldResult);
        Assert.NotNull(newResult);
        Assert.Equal(30, oldResult.Timeline.Canvas.Fps);
        Assert.Null(Assert.Single(oldResult.Timeline.Scenes).Overlays);
        Assert.Equal(12, newResult.Timeline.Canvas.Fps);
        Assert.Empty(Assert.Single(newResult.Timeline.Scenes).Overlays!);
        Assert.False(report.HasErrors, report.Describe());
    }

    [Theory]
    [InlineData(null, VisualFit.ContainBlur)]
    [InlineData(ContainFill.Blur, VisualFit.ContainBlur)]
    [InlineData(ContainFill.Color, VisualFit.Contain)]
    public async Task Build_MediaBackground_FollowsBrandContainFill(ContainFill? fill, VisualFit expected)
    {
        var brand = TestData.Brand();
        using var studio = StudioFixture.Create(brand with { Video = brand.Video with { ContainFill = fill } });
        studio.Temp.WriteBytes("stories/ep01/assets/images/s01.png", [1]);
        var scene = TestData.Scene("s01", Beat.Hook, 2) with
        {
            Characters = [],
            Presentation = new ScenePresentation { Background = PresentationBackground.Media, BackgroundPath = "assets/images/s01.png" },
        };
        var story = TestData.Story(scene) with { Presentation = new StoryPresentation() };
        var report = new ValidationReport();
        var storyPath = studio.Temp.Combine("stories/ep01/story.json");

        var result = await new TimelineBuilder(new FakeMediaProbe(), sceneComposer: new FakeComposer())
            .BuildAsync(story, storyPath, studio.Library, new TimelineBuildOptions(), report.For(storyPath), CancellationToken.None);

        Assert.NotNull(result);
        Assert.False(report.HasErrors, report.Describe());
        Assert.Equal(expected, Assert.Single(result.Timeline.Scenes).Visual.Fit);
        var check = new ValidationReport();
        Assert.NotNull(DocumentLoader.Parse<Timeline>(StudioJson.Serialize(result.Timeline), DocumentKind.Timeline, check.For("timeline.json")));
        Assert.False(check.HasErrors, check.Describe());
    }

    [Fact]
    public void CheckTimeline_InvalidOverlayAndCaptionPositionAreErrors()
    {
        var timeline = TestData.Timeline();
        var first = timeline.Scenes[0] with
        {
            Overlays = [new TimelineOverlay { AssetId = "voice_s1_1", StartMs = 100, EndMs = 101, X = double.NaN, Y = 0, Width = 1, Height = 1 }],
            Captions = [new Caption { Text = "test", StartMs = 0, EndMs = 1000, StyleId = "main", Placement = new CaptionPlacement { X = 0.5, Y = double.PositiveInfinity } }],
        };
        timeline = timeline with { Scenes = [first, timeline.Scenes[1]] };
        var report = new ValidationReport();

        TimelineRules.Check(timeline, ".", report.For("timeline.json"), checkFiles: false);

        foreach (var code in new[] { "TIMELINE_ASSET_TYPE", "TIMELINE_OVERLAY_TOO_SHORT", "TIMELINE_OVERLAY_BOUNDS", "TIMELINE_CAPTION_POSITION" })
            Issues.AssertHas(report, code, Severity.Error);
    }

    [Fact]
    public async Task Build_AnimationPresets_CompileToKeyframesOnLayersAndText()
    {
        using var studio = AnimatedStudio(TestData.Brand());

        var (result, report) = await BuildAnimatedAsync(studio, TestData.AnimatedStory());

        Assert.NotNull(result);
        Issues.AssertNoErrors(report);
        Assert.DoesNotContain(report.Issues, issue => issue.Code == "BUILD_LAYER_ANIMATION");
        var scene = Assert.Single(result.Timeline.Scenes);
        var overlays = scene.Overlays!;
        Assert.Equal(3, overlays.Count);
        Assert.Equal((0, 1350, 0.5), (overlays[0].StartMs, overlays[0].EndMs, overlays[0].X));
        Assert.Equal(TestData.Keys("0:0.6|350:1:EaseOut"), overlays[0].Animation!.Scale!);
        Assert.Equal(TestData.Keys("0:0|350:1"), overlays[0].Animation!.Opacity!);
        Assert.Equal((1350, 3400, 0.05), (overlays[1].StartMs, overlays[1].EndMs, overlays[1].X));
        Assert.Equal(TestData.Keys("0:0.45|350:0:EaseInOut|1700:0|2050:-0.15:EaseIn"), overlays[1].Animation!.X!);
        Assert.Equal(TestData.Keys("1700:1|2050:0"), overlays[1].Animation!.Opacity!);
        Assert.Equal(TestData.Keys("0:0|350:1"), overlays[2].Animation!.Opacity!);
        Assert.Null(overlays[2].Animation!.X);
        var title = Assert.Single(scene.Captions, caption => caption.Placement is not null);
        Assert.Equal(TestData.Keys("0:0.08|350:0:EaseOut"), title.Animation!.Y!);
        Assert.Equal(TestData.Keys("0:0|350:1|1700:1|2050:0"), title.Animation!.Opacity!);
        Assert.All(scene.Captions.Where(caption => caption.Placement is null), caption => Assert.Null(caption.Animation));
        var check = new ValidationReport();
        TimelineRules.Check(result.Timeline, studio.Temp.Combine("stories/ep01"), check.For("timeline.json"), checkFiles: true);
        Assert.NotNull(DocumentLoader.Parse<Timeline>(StudioJson.Serialize(result.Timeline), DocumentKind.Timeline, check.For("timeline.json")));
        Issues.AssertNoErrors(check);
    }

    [Fact]
    public async Task Build_MoveWithoutCharacterOnThePreviousLine_WarnsAndOnlyKeepsTheExit()
    {
        using var studio = AnimatedStudio(TestData.Brand());
        var story = TestData.AnimatedStory();
        var scene = story.Scenes[0];
        var beats = scene.Presentation!.Beats!;
        story = story with
        {
            Scenes = [scene with { Presentation = scene.Presentation with { Beats = [beats[0] with { Visible = false }, beats[1]] } }],
        };

        var (result, report) = await BuildAnimatedAsync(studio, story);

        Assert.NotNull(result);
        var warning = Issues.AssertSingle(report, "BUILD_LAYER_ANIMATION", Severity.Warning);
        Assert.Equal("/scenes/0/presentation/beats", warning.Path);
        var character = Assert.Single(result.Timeline.Scenes[0].Overlays!, overlay => overlay.AssetId.StartsWith("layer_pose_", StringComparison.Ordinal));
        Assert.Equal(TestData.Keys("1700:0|2050:-0.15:EaseIn"), character.Animation!.X!);
    }

    [Fact]
    public async Task Build_LayerAnimationMsZero_TurnsPresetsOff()
    {
        var brand = TestData.Brand();
        using var studio = AnimatedStudio(brand with { Timing = brand.Timing with { LayerAnimationMs = 0 } });

        var (result, report) = await BuildAnimatedAsync(studio, TestData.AnimatedStory());

        Assert.NotNull(result);
        Issues.AssertNoErrors(report);
        var scene = Assert.Single(result.Timeline.Scenes);
        Assert.All(scene.Overlays!, overlay => Assert.Null(overlay.Animation));
        Assert.All(scene.Captions, caption => Assert.Null(caption.Animation));
    }

    [Fact]
    public void Check_MoveOnElement_IsError()
    {
        using var studio = new StudioFixture();
        var story = TestData.AnimatedStory();
        var scene = story.Scenes[0];
        var elements = scene.Presentation!.Elements!;
        story = story with
        {
            Scenes = [scene with { Presentation = scene.Presentation with { Elements = [elements[0] with { AnimateIn = LayerEntrance.Move }, elements[1]] } }],
        };
        var report = new ValidationReport();

        StoryRules.Check(story, studio.Library, report.For("story.json"));

        Assert.Equal("/scenes/0/presentation/elements/0/animateIn", Issues.AssertSingle(report, "STORY_LAYER_ANIMATION", Severity.Error).Path);
    }

    private static StudioFixture AnimatedStudio(Brand brand)
    {
        var studio = StudioFixture.Create(brand);
        studio.Temp.WriteBytes("visuals/characters/long/poses/holding_cup.png", [1]);
        studio.Temp.WriteBytes("stories/ep01/assets/voice/s01-1.wav", [1]);
        studio.Temp.WriteBytes("stories/ep01/assets/voice/s01-2.wav", [1]);
        studio.Temp.WriteBytes("stories/ep01/assets/layered/prop.png", [1]);
        return studio;
    }

    private static async Task<(TimelineBuildResult? Result, ValidationReport Report)> BuildAnimatedAsync(StudioFixture studio, Story story)
    {
        var probe = new FakeMediaProbe();
        probe.Overrides["s01-1.wav"] = new MediaInfo(1000, null, null, false, true);
        probe.Overrides["s01-2.wav"] = new MediaInfo(1700, null, null, false, true);
        var report = new ValidationReport();
        var storyPath = studio.Temp.Combine("stories/ep01/story.json");
        var result = await new TimelineBuilder(probe, sceneComposer: new FakeComposer())
            .BuildAsync(story, storyPath, studio.Library, new TimelineBuildOptions { Compose = true }, report.For(storyPath), CancellationToken.None);
        return (result, report);
    }

    private sealed class FakeComposer : ISceneImageComposer
    {
        public Task GenerateAsync(SceneComposition composition, string outputPath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.WriteAllBytes(outputPath, [1]);
            return Task.CompletedTask;
        }
    }
}
