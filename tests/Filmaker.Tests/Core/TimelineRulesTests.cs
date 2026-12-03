using System.Globalization;
using Filmaker.Core.Models;
using Filmaker.Core.Validation;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

public sealed class TimelineRulesTests
{
    private static readonly TimelineAsset ExtraVoice = new() { Id = "voice_short", Type = AssetType.Audio, Path = "assets/voice/short.wav", DurationMs = 500 };

    private static readonly TimelineAsset SfxPop = new() { Id = "sfx_pop", Type = AssetType.Audio, Path = "assets/sfx/pop.wav", DurationMs = 300 };

    private static readonly TimelineAsset Music = new() { Id = "music_bed", Type = AssetType.Audio, Path = "assets/music/bed.mp3", DurationMs = 10_000 };

    [Fact]
    public void Check_CleanTimeline_HasNoIssues() => Issues.AssertNoIssues(Check(TestData.Timeline()));

    [Fact]
    public void Check_KaraokeTimeline_HasNoIssues() => Issues.AssertNoIssues(Check(TestData.KaraokeTimeline()));

    [Theory]
    [InlineData("Xin|chao", "200-600|700-1300", "/scenes/0/captions/0/words")]
    [InlineData("Xin", "200-600", "/scenes/0/captions/0/words")]
    [InlineData("Xin|chào", "100-600|700-1300", "/scenes/0/captions/0/words/0")]
    [InlineData("Xin|chào", "200-600|500-1300", "/scenes/0/captions/0/words/1")]
    [InlineData("Xin|chào", "200-600|700-650", "/scenes/0/captions/0/words/1")]
    [InlineData("Xin|chào", "200-600|700-1700", "/scenes/0/captions/0/words/1")]
    public void Check_KaraokeWordsNotSpellingOrInsideTheCaption_IsError(string texts, string times, string path)
    {
        var words = texts.Split('|').Zip(times.Split('|'), (text, time) => new CaptionWord
        {
            Text = text,
            StartMs = int.Parse(time.Split('-')[0], CultureInfo.InvariantCulture),
            EndMs = int.Parse(time.Split('-')[1], CultureInfo.InvariantCulture),
        }).ToList();
        var timeline = WithScene(TestData.KaraokeTimeline(), 0, s => s with { Captions = [s.Captions[0] with { Words = words }] });

        Assert.Equal(path, Issues.AssertSingle(Check(timeline), "TIMELINE_CAPTION_WORDS", Severity.Error).Path);
    }

    [Fact]
    public void Check_AnimatedTimeline_HasNoIssues() => Issues.AssertNoIssues(Check(TestData.AnimatedTimeline()));

    [Theory]
    [InlineData("x", "0:0.1|0:0", "x/1")]
    [InlineData("x", "0:0.1|1001:0", "x/1")]
    [InlineData("y", "-1:0", "y/0")]
    [InlineData("x", "0:1.5", "x/0/value")]
    [InlineData("y", "0:NaN", "y/0/value")]
    [InlineData("scale", "0:0", "scale/0/value")]
    [InlineData("scale", "0:1|500:4.5", "scale/1/value")]
    [InlineData("opacity", "0:0.5", "opacity")]
    [InlineData("opacity", "0:1|300:0|600:1", "opacity")]
    public void Check_OverlayKeyframesOutOfOrderOrRange_IsError(string track, string keys, string path)
    {
        var animation = track switch
        {
            "x" => new LayerAnimation { X = TestData.Keys(keys) },
            "y" => new LayerAnimation { Y = TestData.Keys(keys) },
            "scale" => new LayerAnimation { Scale = TestData.Keys(keys) },
            _ => new LayerAnimation { Opacity = TestData.Keys(keys) },
        };
        var timeline = WithScene(TestData.AnimatedTimeline(), 0, s => s with { Overlays = [s.Overlays![0] with { Animation = animation }] });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_LAYER_ANIMATION", Severity.Error);

        Assert.Equal($"/scenes/0/overlays/0/animation/{path}", issue.Path);
    }

    [Fact]
    public void Check_AnimatedCaptionWithoutPlacement_IsError()
    {
        var timeline = WithScene(TestData.AnimatedTimeline(), 0, s => s with { Captions = [s.Captions[0] with { Placement = null }] });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_LAYER_ANIMATION", Severity.Error);

        Assert.Equal("/scenes/0/captions/0/animation", issue.Path);
    }

    [Fact]
    public void Check_CaptionKeyframePastItsEnd_IsError()
    {
        var timeline = WithScene(TestData.AnimatedTimeline(), 0, s => s with
        {
            Captions = [s.Captions[0] with { Animation = new LayerAnimation { Y = TestData.Keys("0:0|1501:0.1") } }],
        });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_LAYER_ANIMATION", Severity.Error);

        Assert.Equal("/scenes/0/captions/0/animation/y/1", issue.Path);
    }

    [Fact]
    public void Check_FilesMissing_ReportsEachAssetPath()
    {
        using var temp = new TempDirectory("timeline");

        var report = Check(TestData.Timeline(), temp.Root, checkFiles: true);

        var missing = report.Issues.Where(i => i.Code == "FILE_MISSING").Select(i => i.Path).ToArray();
        Assert.Equal(new[] { "/assets/0/path", "/assets/1/path", "/assets/2/path", "/assets/3/path" }, missing);
    }

    [Fact]
    public void Check_FilesPresent_HasNoIssues()
    {
        using var temp = new TempDirectory("timeline");
        var timeline = TestData.Timeline();
        foreach (var asset in timeline.Assets)
        {
            temp.WriteBytes(asset.Path, [1]);
        }

        Issues.AssertNoIssues(Check(timeline, temp.Root, checkFiles: true));
    }

    [Fact]
    public void Check_DuplicateAssetId_IsError()
    {
        var timeline = TestData.Timeline();
        timeline = timeline with { Assets = [.. timeline.Assets, timeline.Assets[1] with { Path = "assets/images/other.png" }] };

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_DUPLICATE_ASSET", Severity.Error);

        Assert.Equal("/assets/4/id", issue.Path);
    }

    [Fact]
    public void Check_DuplicateSceneId_IsError() =>
        Issues.AssertSingle(Check(WithScene(TestData.Timeline(), 1, s => s with { Id = "s1" })), "TIMELINE_DUPLICATE_SCENE", Severity.Error);

    [Fact]
    public void Check_UnknownVisualAsset_IsError()
    {
        var report = Check(WithScene(TestData.Timeline(), 0, s => s with { Visual = s.Visual with { AssetId = "img_missing" } }));

        Assert.Equal("/scenes/0/visual/assetId", Issues.AssertSingle(report, "TIMELINE_UNKNOWN_ASSET", Severity.Error).Path);
        Assert.Equal("/assets/1", Issues.AssertSingle(report, "TIMELINE_UNUSED_ASSET", Severity.Warning).Path);
    }

    [Fact]
    public void Check_AudioUsedAsVisual_IsError()
    {
        var timeline = WithScene(TestData.Timeline(), 1, s => s with { Visual = s.Visual with { AssetId = "voice_s1_1" } });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_ASSET_TYPE", Severity.Error);

        Assert.Equal("/scenes/1/visual/assetId", issue.Path);
    }

    [Fact]
    public void Check_ImageUsedAsVoice_IsError()
    {
        var timeline = WithScene(TestData.Timeline(), 0, s => s with { Voice = [new AudioClip { AssetId = "img_s2", StartMs = 150 }] });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_ASSET_TYPE", Severity.Error);

        Assert.Equal("/scenes/0/voice/0/assetId", issue.Path);
    }

    [Fact]
    public void Check_UnknownCaptionFontAsset_IsError()
    {
        var timeline = TestData.Timeline();
        timeline = timeline with { CaptionStyles = new Dictionary<string, TimelineCaptionStyle> { ["main"] = TestData.TimelineStyle() with { FontAssetId = "font_missing" } } };

        var report = Check(timeline);

        Assert.Equal("/captionStyles/main/fontAssetId", Issues.AssertSingle(report, "TIMELINE_UNKNOWN_ASSET", Severity.Error).Path);
        Issues.AssertSingle(report, "TIMELINE_UNUSED_ASSET", Severity.Warning);
    }

    [Fact]
    public void Check_CaptionStyleWithoutFontAsset_IsAccepted()
    {
        var timeline = TestData.Timeline();
        timeline = timeline with
        {
            Assets = timeline.Assets.Where(a => a.Type != AssetType.Font).ToArray(),
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle> { ["main"] = TestData.TimelineStyle() with { FontAssetId = null } },
        };

        Issues.AssertNoIssues(Check(timeline));
    }

    [Fact]
    public void Check_CanvasNotVertical_IsWarning() =>
        Issues.AssertSingle(Check(TestData.Timeline() with { Canvas = TestData.Timeline().Canvas with { Height = 1080 } }), "TIMELINE_CANVAS_ASPECT", Severity.Warning);

    [Fact]
    public void Check_GapBetweenScenes_IsError()
    {
        var report = Check(WithScene(TestData.Timeline(), 1, s => s with { StartMs = 2100 }));

        Assert.Equal("/scenes/1/startMs", Issues.AssertSingle(report, "TIMELINE_GAP", Severity.Error).Path);
        Issues.AssertSingle(report, "TIMELINE_DURATION_MISMATCH", Severity.Error);
    }

    [Fact]
    public void Check_OverlappingScenes_IsError() =>
        Issues.AssertSingle(Check(WithScene(TestData.Timeline(), 1, s => s with { StartMs = 1900 })), "TIMELINE_OVERLAP", Severity.Error);

    [Fact]
    public void Check_DurationNotEqualToLastSceneEnd_IsError()
    {
        var issue = Issues.AssertSingle(Check(TestData.Timeline() with { DurationMs = 5000 }), "TIMELINE_DURATION_MISMATCH", Severity.Error);

        Assert.Equal("/durationMs", issue.Path);
    }

    [Fact]
    public void Check_MotionOnVideoClip_IsWarning()
    {
        var timeline = TestData.Timeline();
        var clip = new TimelineAsset { Id = "clip_s2", Type = AssetType.Video, Path = "assets/clips/s2.mp4", DurationMs = 3000 };
        timeline = WithScene(timeline with { Assets = [.. timeline.Assets, clip] }, 1, s => s with
        {
            Visual = new TimelineVisual { AssetId = "clip_s2", Fit = VisualFit.Cover, Motion = TestData.Motion(1, 0.5, 0.5, 1.1, 0.5, 0.5) },
        });

        var report = Check(timeline);

        Assert.Equal("/scenes/1/visual/motion", Issues.AssertSingle(report, "TIMELINE_MOTION_IGNORED", Severity.Warning).Path);
        Issues.AssertSingle(report, "TIMELINE_UNUSED_ASSET", Severity.Warning);
        Issues.AssertNoErrors(report);
    }

    [Theory]
    [InlineData(1.0, 0.4, true)]
    [InlineData(1.0, 0.5, false)]
    [InlineData(1.25, 0.4, false)]
    [InlineData(1.25, 0.35, true)]
    public void Check_MotionCentreOutsideImage_IsWarning(double scale, double x, bool expectWarning)
    {
        var timeline = WithScene(TestData.Timeline(), 0, s => s with { Visual = s.Visual with { Motion = TestData.Motion(scale, x, 0.5, scale, 0.5, 0.5) } });

        var report = Check(timeline);

        if (expectWarning)
        {
            Issues.AssertSingle(report, "TIMELINE_MOTION_CLAMPED", Severity.Warning);
        }
        else
        {
            Issues.AssertNoIssues(report);
        }
    }

    [Fact]
    public void Check_VoiceRunningPastSceneEnd_IsWarning()
    {
        var report = Check(WithScene(TestData.Timeline(), 0, s => s with { Voice = [new AudioClip { AssetId = "voice_s1_1", StartMs = 600 }] }));

        Assert.Equal("/scenes/0/voice/0", Issues.AssertSingle(report, "TIMELINE_VOICE_OVERFLOW", Severity.Warning).Path);
        Issues.AssertNoErrors(report);
    }

    [Fact]
    public void Check_VoiceRunningPastVideoEnd_IsError()
    {
        var timeline = WithScene(TestData.Timeline(), 1, s => s with { Voice = [new AudioClip { AssetId = "voice_s1_1", StartMs = 1000 }] });
        timeline = WithScene(timeline, 0, s => s with { Voice = [] });

        var report = Check(timeline);

        Issues.AssertSingle(report, "TIMELINE_AUDIO_PAST_END", Severity.Error);
        Issues.AssertSingle(report, "TIMELINE_VOICE_OVERFLOW", Severity.Warning);
    }

    [Fact]
    public void Check_OverlappingVoiceClips_IsWarning()
    {
        var timeline = TestData.Timeline();
        timeline = WithScene(timeline with { Assets = [.. timeline.Assets, ExtraVoice] }, 0, s => s with
        {
            Voice = [.. s.Voice, new AudioClip { AssetId = ExtraVoice.Id, StartMs = 1000 }],
        });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_VOICE_OVERLAP", Severity.Warning);

        Assert.Equal("/scenes/0/voice/1", issue.Path);
    }

    [Fact]
    public void Check_BackToBackVoiceClips_AreAccepted()
    {
        var timeline = TestData.Timeline();
        var tail = ExtraVoice with { DurationMs = 350 };
        timeline = WithScene(timeline with { Assets = [.. timeline.Assets, tail] }, 0, s => s with
        {
            Voice = [.. s.Voice, new AudioClip { AssetId = tail.Id, StartMs = 1650 }],
        });

        Issues.AssertNoIssues(Check(timeline));
    }

    [Fact]
    public void Check_ValidMusicCue_HasNoIssues() => Issues.AssertNoIssues(Check(WithMusic(Cue())));

    [Theory]
    [InlineData(0, 4500)]
    [InlineData(2000, 2000)]
    [InlineData(3000, 1000)]
    public void Check_MusicCueOutsideVideo_IsError(int startMs, int endMs)
    {
        var issue = Issues.AssertSingle(Check(WithMusic(Cue() with { StartMs = startMs, EndMs = endMs })), "TIMELINE_MUSIC_RANGE", Severity.Error);

        Assert.Equal("/music/0", issue.Path);
    }

    [Fact]
    public void Check_MusicFadesLongerThanCue_IsWarning() =>
        Issues.AssertSingle(Check(WithMusic(Cue() with { FadeInMs = 3000, FadeOutMs = 1200 })), "TIMELINE_MUSIC_FADE", Severity.Warning);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Check_MusicShorterThanCue_WarnsUnlessLooped(bool loop, bool expectWarning)
    {
        var report = Check(WithMusic(Cue() with { Loop = loop }, Music with { DurationMs = 3000 }));

        if (expectWarning)
        {
            Issues.AssertSingle(report, "TIMELINE_MUSIC_SHORT", Severity.Warning);
        }
        else
        {
            Issues.AssertNoIssues(report);
        }
    }

    [Fact]
    public void Check_UnusedAsset_IsWarning()
    {
        var timeline = TestData.Timeline();

        var issue = Issues.AssertSingle(Check(timeline with { Assets = [.. timeline.Assets, Music] }), "TIMELINE_UNUSED_ASSET", Severity.Warning);

        Assert.Equal("/assets/4", issue.Path);
    }

    [Fact]
    public void Check_TransitionIntoFirstScene_IsError()
    {
        var timeline = WithScene(TestData.Timeline(), 0, s => s with { TransitionIn = new TimelineTransition { Type = TransitionType.Fade, DurationMs = 200 } });

        var issue = Issues.AssertSingle(Check(timeline), "TIMELINE_FIRST_TRANSITION", Severity.Error);

        Assert.Equal("/scenes/0/transitionIn", issue.Path);
    }

    [Theory]
    [InlineData(4000, 0)]
    [InlineData(4100, 2)]
    public void Check_TransitionLongerThanNeighbours_IsError(int transitionMs, int expectedErrors)
    {
        var timeline = WithScene(TestData.Timeline(), 1, s => s with { TransitionIn = new TimelineTransition { Type = TransitionType.Fade, DurationMs = transitionMs } });

        var report = Check(timeline);

        Assert.Equal(expectedErrors, report.Issues.Count(i => i.Code == "TIMELINE_TRANSITION_TOO_LONG" && i.Severity == Severity.Error));
        Assert.Equal(expectedErrors, report.ErrorCount);
    }

    [Theory]
    [InlineData(1999, false)]
    [InlineData(2000, true)]
    public void Check_SfxStartingAfterSceneEnd_IsError(int startMs, bool expectError)
    {
        var timeline = TestData.Timeline();
        timeline = WithScene(timeline with { Assets = [.. timeline.Assets, SfxPop] }, 0, s => s with { Sfx = [new AudioClip { AssetId = SfxPop.Id, StartMs = startMs }] });

        var report = Check(timeline);

        if (expectError)
        {
            Assert.Equal("/scenes/0/sfx/0/startMs", Issues.AssertSingle(report, "TIMELINE_CLIP_OUT_OF_SCENE", Severity.Error).Path);
        }
        else
        {
            Issues.AssertNoIssues(report);
        }
    }

    [Theory]
    [InlineData(1650, 150)]
    [InlineData(800, 800)]
    public void Check_CaptionEndingBeforeItStarts_IsError(int startMs, int endMs)
    {
        var issue = Issues.AssertSingle(Check(WithCaptions(Caption(startMs, endMs))), "TIMELINE_CAPTION_RANGE", Severity.Error);

        Assert.Equal("/scenes/0/captions/0", issue.Path);
    }

    [Fact]
    public void Check_CaptionEndingAfterScene_IsError() =>
        Issues.AssertSingle(Check(WithCaptions(Caption(150, 2100))), "TIMELINE_CAPTION_OUT_OF_SCENE", Severity.Error);

    [Fact]
    public void Check_CaptionWithUnknownStyle_IsError()
    {
        var issue = Issues.AssertSingle(Check(WithCaptions(Caption(150, 1650, "title"))), "TIMELINE_UNKNOWN_STYLE", Severity.Error);

        Assert.Equal("/scenes/0/captions/0/styleId", issue.Path);
    }

    [Fact]
    public void Check_OverlappingCaptionsOfSameStyle_IsWarning()
    {
        var issue = Issues.AssertSingle(Check(WithCaptions(Caption(150, 1000), Caption(900, 1800))), "TIMELINE_CAPTION_OVERLAP", Severity.Warning);

        Assert.Equal("/scenes/0/captions/1", issue.Path);
    }

    [Fact]
    public void Check_BackToBackCaptions_AreAccepted() =>
        Issues.AssertNoIssues(Check(WithCaptions(Caption(150, 1000), Caption(1000, 1800))));

    [Fact]
    public void Check_OverlappingCaptionsOfDifferentStyles_AreAccepted()
    {
        var timeline = WithCaptions(Caption(150, 1650), Caption(150, 1650, "title"));
        timeline = timeline with
        {
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>
            {
                ["main"] = TestData.TimelineStyle(),
                ["title"] = TestData.TimelineStyle(CaptionPosition.Top),
            },
        };

        Issues.AssertNoIssues(Check(timeline));
    }

    private static ValidationReport Check(Timeline timeline, string? directory = null, bool checkFiles = false)
    {
        var report = new ValidationReport();
        TimelineRules.Check(timeline, directory ?? TempDirectory.BaseRoot, report.For("timeline.json"), checkFiles);
        return report;
    }

    private static Timeline WithScene(Timeline timeline, int index, Func<TimelineScene, TimelineScene> change)
    {
        var scenes = timeline.Scenes.ToArray();
        scenes[index] = change(scenes[index]);
        return timeline with { Scenes = scenes };
    }

    private static Timeline WithCaptions(params Caption[] captions) =>
        WithScene(TestData.Timeline(), 0, s => s with { Captions = captions });

    private static Caption Caption(int startMs, int endMs, string styleId = "main") =>
        new() { Text = "Xin chào", StartMs = startMs, EndMs = endMs, StyleId = styleId };

    private static MusicCue Cue() => new()
    {
        AssetId = Music.Id,
        StartMs = 0,
        EndMs = 4000,
        GainDb = -20,
        FadeInMs = 500,
        FadeOutMs = 1200,
        Loop = false,
    };

    private static Timeline WithMusic(MusicCue cue, TimelineAsset? asset = null)
    {
        var timeline = TestData.Timeline();
        return timeline with { Assets = [.. timeline.Assets, asset ?? Music], Music = [cue] };
    }
}
