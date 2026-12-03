using Filmaker.Core.Models;
using Filmaker.Media;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Media;

public sealed class PlanFramesTests
{
    [Fact]
    public void PlanFrames_TwoScenesWithFade_SplitsTransitionAroundTheCut()
    {
        var plan = FilterGraphBuilder.PlanFrames(TestData.Timeline());

        Assert.Equal(30, plan.Fps);
        Assert.Equal(120, plan.TotalFrames);
        Assert.Equal(4.0, plan.TotalSeconds, 9);
        Assert.Equal(new SceneFrames(0, 60, 0, 0, 3), plan.Scenes[0]);
        Assert.Equal(new SceneFrames(60, 60, 6, 3, 0), plan.Scenes[1]);
        Assert.Equal(63, plan.Scenes[0].SegmentFrames);
        Assert.Equal(63, plan.Scenes[1].SegmentFrames);
    }

    [Fact]
    public void PlanFrames_UnalignedMilliseconds_SceneFramesSumToTotal()
    {
        var timeline = TestData.Timeline() with
        {
            DurationMs = 3500,
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 1234, "img_s1"),
                TestData.TimelineScene("s2", 1234, 1111, "img_s2"),
                TestData.TimelineScene("s3", 2345, 1155, "img_s1"),
            ],
        };

        var plan = FilterGraphBuilder.PlanFrames(timeline);

        Assert.Equal(105, plan.TotalFrames);
        Assert.Equal([0, 37, 70], plan.Scenes.Select(s => s.Start));
        Assert.Equal(plan.TotalFrames, plan.Scenes.Sum(s => s.Frames));
        for (var i = 1; i < plan.Scenes.Count; i++)
        {
            Assert.Equal(plan.Scenes[i - 1].Start + plan.Scenes[i - 1].Frames, plan.Scenes[i].Start);
        }
    }

    [Fact]
    public void PlanFrames_TransitionLongerThanScene_IsClampedToShorterNeighbour()
    {
        var timeline = TestData.Timeline() with
        {
            DurationMs = 3000,
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 1000, "img_s1"),
                TestData.TimelineScene("s2", 1000, 2000, "img_s2", new TimelineTransition { Type = TransitionType.Fade, DurationMs = 5000 }),
            ],
        };

        var plan = FilterGraphBuilder.PlanFrames(timeline);

        Assert.Equal(30, plan.Scenes[1].TransitionFrames);
        Assert.Equal(15, plan.Scenes[1].Lead);
        Assert.Equal(15, plan.Scenes[0].Trail);
    }

    [Fact]
    public void PlanFrames_VeryShortTransition_UsesAtLeastTwoFrames()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1"),
                TestData.TimelineScene("s2", 2000, 2000, "img_s2", new TimelineTransition { Type = TransitionType.Dissolve, DurationMs = 30 }),
            ],
        };

        var plan = FilterGraphBuilder.PlanFrames(timeline);

        Assert.Equal(2, plan.Scenes[1].TransitionFrames);
        Assert.Equal(1, plan.Scenes[1].Lead);
        Assert.Equal(1, plan.Scenes[0].Trail);
    }

    [Fact]
    public void PlanFrames_OddTransitionFrames_LeadPlusTrailEqualsTransition()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1"),
                TestData.TimelineScene("s2", 2000, 2000, "img_s2", new TimelineTransition { Type = TransitionType.Fade, DurationMs = 233 }),
            ],
        };

        var plan = FilterGraphBuilder.PlanFrames(timeline);

        Assert.Equal(7, plan.Scenes[1].TransitionFrames);
        Assert.Equal(plan.Scenes[1].TransitionFrames, plan.Scenes[1].Lead + plan.Scenes[0].Trail);
    }

    [Fact]
    public void PlanFrames_CutTransition_HasNoTransitionFrames()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1"),
                TestData.TimelineScene("s2", 2000, 2000, "img_s2", new TimelineTransition { Type = TransitionType.Cut, DurationMs = 0 }),
            ],
        };

        var plan = FilterGraphBuilder.PlanFrames(timeline);

        Assert.All(plan.Scenes, s => Assert.Equal(0, s.TransitionFrames + s.Lead + s.Trail));
    }

    [Fact]
    public void PlanFrames_SceneShorterThanOneFrame_Throws()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 3990, "img_s1"),
                TestData.TimelineScene("s2", 3990, 10, "img_s2"),
            ],
        };

        Assert.Throws<RenderException>(() => FilterGraphBuilder.PlanFrames(timeline));
    }
}

public sealed class VideoGraphTests
{
    [Fact]
    public void BuildVideoGraph_StillsWithFadeAndCaptions_ProducesExpectedChain()
    {
        var timeline = TestData.Timeline();
        var plan = FilterGraphBuilder.PlanFrames(timeline);

        var graph = FilterGraphBuilder.BuildVideoGraph(timeline, plan, [AssetType.Image, AssetType.Image], "captions.ass", "fonts");

        Assert.StartsWith("[0:v]scale=2160:3840:force_original_aspect_ratio=increase:flags=lanczos,crop=2160:3840", graph);
        Assert.Contains("loop=loop=62:size=1:start=0", graph);
        Assert.Contains("zoompan=z='1':", graph);
        Assert.Contains(":d=1:s=1080x1920:fps=30", graph);
        Assert.Contains("[1:v]", graph);
        Assert.Contains("[v0][v1]xfade=transition=fade:duration=0.2:offset=1.9,setpts=N/30/TB,settb=1/30[j1];", graph);
        Assert.EndsWith("[j1]ass=filename=captions.ass:fontsdir=fonts,format=yuv420p[vout]", graph);
    }

    [Fact]
    public void BuildVideoGraph_HardCut_UsesConcat()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes = [TestData.TimelineScene("s1", 0, 2000, "img_s1"), TestData.TimelineScene("s2", 2000, 2000, "img_s2")],
        };

        var graph = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Image, AssetType.Image], null, null);

        Assert.Contains("[v0][v1]concat=n=2:v=1:a=0", graph);
        Assert.DoesNotContain("xfade", graph);
        Assert.DoesNotContain("ass=", graph);
        Assert.EndsWith("[j1]format=yuv420p[vout]", graph);
    }

    [Fact]
    public void BuildVideoGraph_VideoClip_ConformsAndPadsInsteadOfZoompan()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes = [TestData.TimelineScene("s1", 0, 4000, "img_s1")],
        };

        var graph = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Video], null, null);

        Assert.StartsWith("[0:v]fps=30,scale=1080:1920:force_original_aspect_ratio=increase", graph);
        Assert.Contains("tpad=stop=120:stop_mode=clone,trim=end_frame=120", graph);
        Assert.DoesNotContain("zoompan", graph);
        Assert.EndsWith("[v0]format=yuv420p[vout]", graph);
    }

    [Fact]
    public void BuildVideoGraph_ContainFit_PadsWithCanvasBackground()
    {
        var scene = TestData.TimelineScene("s1", 0, 4000, "img_s1");
        var timeline = TestData.Timeline() with
        {
            Scenes = [scene with { Visual = scene.Visual with { Fit = VisualFit.Contain } }],
        };

        var graph = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Image], null, null);

        Assert.Contains("force_original_aspect_ratio=decrease", graph);
        Assert.Contains("pad=2160:3840:(ow-iw)/2:(oh-ih)/2:color=0xFFF8E7", graph);
    }

    [Fact]
    public void BuildVideoGraph_ContainBlurFit_LayersPictureOverBlurredFill()
    {
        var scene = TestData.TimelineScene("s1", 0, 4000, "img_s1");
        var timeline = TestData.Timeline() with
        {
            Scenes = [scene with { Visual = scene.Visual with { Fit = VisualFit.ContainBlur } }],
        };

        var still = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Image], null, null);
        var clip = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Video], null, null);

        Assert.StartsWith("[0:v]split=2[v0_fill_in][v0_fit_in];\n[v0_fill_in]scale=540:960:force_original_aspect_ratio=increase", still);
        Assert.Contains("crop=540:960,gblur=sigma=20,eq=brightness=-0.08,scale=2160:3840:flags=bicubic,setsar=1[v0_fill];", still);
        Assert.Contains("[v0_fit_in]scale=2160:3840:force_original_aspect_ratio=decrease:flags=lanczos,setsar=1[v0_fit];", still);
        Assert.Contains("[v0_fill][v0_fit]overlay=x=(W-w)/2:y=(H-h)/2,setsar=1,format=yuv420p,loop=loop=", still);
        Assert.DoesNotContain("pad=", still);
        Assert.StartsWith("[0:v]fps=30,split=2[v0_fill_in][v0_fit_in];", clip);
        Assert.Contains("crop=270:480,gblur=sigma=10,", clip);
        Assert.Contains("overlay=x=(W-w)/2:y=(H-h)/2,setsar=1,format=yuv420p,trim=end_frame=120", clip);
    }

    [Theory]
    [InlineData(@"C:\work\captions.ass")]
    [InlineData("my captions.ass")]
    [InlineData("caps:ass")]
    [InlineData("")]
    public void BuildVideoGraph_UnsafeSubtitlePath_Throws(string subtitleFile)
    {
        var timeline = TestData.Timeline();

        Assert.Throws<ArgumentException>(() =>
            FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Image, AssetType.Image], subtitleFile, null));
    }

    [Fact]
    public void BuildVideoGraph_CommaDecimalCulture_UsesInvariantNumbers()
    {
        using var culture = new CultureScope("de-DE");
        var timeline = TestData.Timeline() with
        {
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1") with
                {
                    Visual = new TimelineVisual { AssetId = "img_s1", Fit = VisualFit.Cover, Motion = TestData.Motion(1, 0.5, 0.5, 1.12, 0.5, 0.46) },
                },
                TestData.TimelineScene("s2", 2000, 2000, "img_s2", new TimelineTransition { Type = TransitionType.Fade, DurationMs = 200 }),
            ],
        };

        var graph = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Image, AssetType.Image], null, null);

        Assert.Contains("duration=0.2:offset=1.9", graph);
        Assert.Contains("(1+(0.12)*", graph);
        Assert.Contains("(0.5+(-0.04)*", graph);
        Assert.DoesNotContain("0,5", graph);
        Assert.DoesNotContain("0,12", graph);
    }

    [Fact]
    public void ZoompanExpressions_StaticMotion_UsesConstants()
    {
        var (zoom, x, y) = FilterGraphBuilder.ZoompanExpressions(TestData.Motion(1, 0.5, 0.5, 1, 0.5, 0.5, Easing.Linear), 60, 30);

        Assert.Equal("1", zoom);
        Assert.Equal("clip(0.5*iw-iw/zoom/2,0,iw-iw/zoom)", x);
        Assert.Equal("clip(0.5*ih-ih/zoom/2,0,ih-ih/zoom)", y);
    }

    [Theory]
    [InlineData(Easing.Linear, "*min(on/59,1))")]
    [InlineData(Easing.EaseIn, "*pow(min(on/59,1),2))")]
    [InlineData(Easing.EaseOut, "*(1-pow(1-min(on/59,1),2)))")]
    [InlineData(Easing.EaseInOut, "*(1-cos(PI*min(on/59,1)))/2)")]
    public void ZoompanExpressions_Easing_ShapesProgress(Easing easing, string expectedZoomSuffix)
    {
        var (zoom, _, _) = FilterGraphBuilder.ZoompanExpressions(TestData.Motion(1, 0.5, 0.5, 1.2, 0.5, 0.5, easing), 60, 30);

        Assert.StartsWith("(1+(0.2)", zoom);
        Assert.EndsWith(expectedZoomSuffix, zoom);
    }

    [Fact]
    public void ZoompanExpressions_CenterOutsideImage_IsClamped()
    {
        // At 1.25× the visible window is 0.8 wide, so the centre must stay within [0.4, 0.6].
        var (_, x, _) = FilterGraphBuilder.ZoompanExpressions(TestData.Motion(1.25, 0.1, 0.5, 1.25, 0.1, 0.5), 30, 30);

        Assert.Equal("clip(0.4*iw-iw/zoom/2,0,iw-iw/zoom)", x);
    }

    [Fact]
    public void ZoompanExpressions_Shake_AddsDecayingOscillation()
    {
        var motion = TestData.Motion(1.1, 0.5, 0.5, 1.14, 0.5, 0.48, Easing.EaseOut) with
        {
            Shake = new MotionShake { Amplitude = 0.008, FrequencyHz = 11, Decay = true },
        };

        var (_, x, y) = FilterGraphBuilder.ZoompanExpressions(motion, 60, 30);

        Assert.Contains("+0.008*iw*sin(2*PI*11*on/30)*(1-min(on/59,1))", x);
        Assert.Contains("+0.008*ih*sin(2*PI*11*on/30+1.3)*(1-min(on/59,1))", y);
    }

    [Fact]
    public void TrackExpression_HoldsFirstValueThenEasesBetweenFramesAndHoldsTheLast()
    {
        var expression = FilterGraphBuilder.TrackExpression(TestData.Keys("0:0.15|500:0:EaseOut"), ms => 5 + ms / 50, 1080);

        Assert.Equal("if(lt(n,5),162,if(lt(n,15),(162+(-162)*(1-pow(1-(n-5)/10,2))),0))", expression);
    }

    [Fact]
    public void TrackExpression_FlatAndSubFrameSegments_CollapseToConstants()
    {
        var expression = FilterGraphBuilder.TrackExpression(TestData.Keys("0:0.5|10:0.2|500:0.2"), ms => ms / 50, 1);

        Assert.Equal("if(lt(n,10),0.2,0.2)", expression);
    }

    [Fact]
    public void AnimatedLayer_BakesPlateThenScalesPerFrameAndFadesAlpha()
    {
        var animation = new LayerAnimation { Scale = TestData.Keys("0:0.6|500:1:EaseOut"), Opacity = TestData.Keys("0:0|500:1|1500:1|2000:0") };

        var layer = FilterGraphBuilder.AnimatedLayer("2:v", "v0_image0", "v0_l0", animation, ms => ms * 30 / 1000,
            TestData.Timeline().Canvas, 400, 300, 61, whitePlate: true, "lớp");

        const string factor = "if(lt(n,15),(0.6+(0.4)*(1-pow(1-(n-0)/15,2))),1)";
        Assert.Equal(
            "[2:v]scale=400:300:force_original_aspect_ratio=decrease:flags=lanczos,format=rgba,setsar=1[v0_l0_picture];\n"
            + "color=c=white:s=400x300:r=30,format=rgba,trim=end_frame=1,setsar=1[v0_l0_plate];\n"
            + "[v0_l0_plate][v0_l0_picture]overlay=x=(W-w)/2:y=(H-h)/2:format=rgb,format=rgba"
            + ",loop=loop=60:size=1:start=0,setpts=N/30/TB,settb=1/30"
            + ",fade=t=in:s=0:n=15:alpha=1,fade=t=out:s=45:n=15:alpha=1"
            + $",scale=w='max(1,round(iw*{factor}))':h='max(1,round(ih*{factor}))':eval=frame:flags=bicubic[v0_image0];\n",
            layer.Chain);
        Assert.Equal(("", ""), (layer.OffsetX, layer.OffsetY));
    }

    [Fact]
    public void AnimatedLayer_OpacityNotRenderableAsFades_Throws()
    {
        var animation = new LayerAnimation { Opacity = TestData.Keys("0:0.5") };

        var error = Assert.Throws<RenderException>(() => FilterGraphBuilder.AnimatedLayer("2:v", "out", "l", animation, ms => ms,
            TestData.Timeline().Canvas, 10, 10, 10, whitePlate: false, "Lớp 'x'"));

        Assert.StartsWith("Lớp 'x': opacity", error.Message);
    }

    [Fact]
    public void BuildVideoGraph_AnimatedOverlay_OffsetsTheOverlayPositionPerFrame()
    {
        var timeline = TestData.AnimatedTimeline();

        var graph = FilterGraphBuilder.BuildVideoGraph(timeline, FilterGraphBuilder.PlanFrames(timeline), [AssetType.Image, AssetType.Image], null, null,
            new Dictionary<string, int> { ["img_s1"] = 2 });

        Assert.Contains("[2:v]scale=324:576:force_original_aspect_ratio=decrease", graph);
        Assert.Contains(",fade=t=in:s=0:n=11:alpha=1,fade=t=out:s=20:n=10:alpha=1[v0_image0];", graph);
        Assert.Contains("[v0_base][v0_image0]overlay=x='108+(324-w)/2+if(lt(n,11),(162+(-162)*(1-pow(1-(n-0)/11,2))),0)':y='192+(576-h)/2'", graph);
        Assert.DoesNotContain("drawbox", graph);
    }

    [Fact]
    public void XfadeName_EveryTransitionType_IsKnownToFfmpeg()
    {
        string[] known =
        [
            "fade", "dissolve", "fadeblack", "fadewhite", "slideleft", "slideright", "slideup", "slidedown",
            "wipeleft", "wiperight", "smoothleft", "smoothright", "zoomin", "circleopen",
        ];

        foreach (var type in Enum.GetValues<TransitionType>().Where(t => t != TransitionType.Cut))
        {
            Assert.Contains(FilterGraphBuilder.XfadeName(type), known);
        }
    }
}

public sealed class AudioGraphTests
{
    private static MusicCue Cue(int endMs = 4000, bool loop = false, int fadeInMs = 500, int fadeOutMs = 1200) => new()
    {
        AssetId = "music",
        StartMs = 0,
        EndMs = endMs,
        GainDb = -20,
        FadeInMs = fadeInMs,
        FadeOutMs = fadeOutMs,
        Loop = loop,
    };

    [Fact]
    public void BuildAudioMix_NoInputs_ProducesSilence()
    {
        var mix = FilterGraphBuilder.BuildAudioMix([], 4, duckMusic: true);

        Assert.Empty(mix.InputArguments);
        Assert.Equal("anullsrc=r=48000:cl=stereo,atrim=duration=4[aout]", mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_SingleVoice_DelaysAndPadsWithoutVolume()
    {
        var mix = FilterGraphBuilder.BuildAudioMix([new AudioInput("voice.wav", AudioBus.Voice, 150, 0)], 4, duckMusic: true);

        Assert.Equal(["-i", "voice.wav"], mix.InputArguments);
        Assert.Equal(
            "[0:a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,adelay=delays=150:all=1[a0];\n"
            + "[a0]apad=whole_dur=4,atrim=duration=4[aout]",
            mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_VoicesAndSfx_MixesBusesWithoutNormalisation()
    {
        var mix = FilterGraphBuilder.BuildAudioMix(
            [
                new AudioInput("v1.wav", AudioBus.Voice, 150, 0),
                new AudioInput("v2.wav", AudioBus.Voice, 2150, 0),
                new AudioInput("pop.wav", AudioBus.Sfx, 0, -6),
            ],
            4,
            duckMusic: true);

        Assert.Equal(["-i", "v1.wav", "-i", "v2.wav", "-i", "pop.wav"], mix.InputArguments);
        Assert.Contains("[2:a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,volume=-6dB[a2];", mix.Graph);
        Assert.Contains("[a0][a1]amix=inputs=2:normalize=0:duration=longest:dropout_transition=0[voice];", mix.Graph);
        Assert.EndsWith("[voice][a2]amix=inputs=2:normalize=0:duration=longest:dropout_transition=0,apad=whole_dur=4,atrim=duration=4[aout]", mix.Graph);
        Assert.DoesNotContain("sidechaincompress", mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_LoopedMusicUnderVoice_LoopsFadesAndDucks()
    {
        var mix = FilterGraphBuilder.BuildAudioMix(
            [
                new AudioInput("voice.wav", AudioBus.Voice, 150, 0),
                new AudioInput("music.mp3", AudioBus.Music, 0, -20, Cue(loop: true)),
            ],
            4,
            duckMusic: true);

        Assert.Equal(["-i", "voice.wav", "-stream_loop", "-1", "-i", "music.mp3"], mix.InputArguments);
        Assert.Contains(",atrim=duration=4,asetpts=PTS-STARTPTS,volume=-20dB,afade=t=in:st=0:d=0.5,afade=t=out:st=2.8:d=1.2[a1];", mix.Graph);
        Assert.Contains("[a1]apad=whole_dur=4[music_bed];", mix.Graph);
        Assert.Contains("[a0]asplit=2[voice_main][voice_key];", mix.Graph);
        Assert.Contains("[music_bed][voice_sc]sidechaincompress=", mix.Graph);
        Assert.EndsWith("[voice_main][music_ducked]amix=inputs=2:normalize=0:duration=longest:dropout_transition=0,apad=whole_dur=4,atrim=duration=4[aout]", mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_DuckingDisabled_MixesMusicAsIs()
    {
        var mix = FilterGraphBuilder.BuildAudioMix(
            [
                new AudioInput("voice.wav", AudioBus.Voice, 0, 0),
                new AudioInput("music.mp3", AudioBus.Music, 0, -20, Cue()),
            ],
            4,
            duckMusic: false);

        Assert.DoesNotContain("-stream_loop", mix.InputArguments);
        Assert.DoesNotContain("sidechaincompress", mix.Graph);
        Assert.Contains("[a0][music_bed]amix=inputs=2", mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_MusicWithoutVoice_IsNotDucked()
    {
        var mix = FilterGraphBuilder.BuildAudioMix([new AudioInput("music.mp3", AudioBus.Music, 0, -20, Cue())], 4, duckMusic: true);

        Assert.DoesNotContain("sidechaincompress", mix.Graph);
        Assert.EndsWith("[music_bed]apad=whole_dur=4,atrim=duration=4[aout]", mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_FadesLongerThanCue_AreScaledToFit()
    {
        var mix = FilterGraphBuilder.BuildAudioMix([new AudioInput("music.mp3", AudioBus.Music, 0, 0, Cue(endMs: 1000))], 4, duckMusic: true);

        Assert.Contains("atrim=duration=1,asetpts=PTS-STARTPTS,afade=t=in:st=0:d=0.294,afade=t=out:st=0.294:d=0.706", mix.Graph);
    }

    [Fact]
    public void BuildAudioMix_CommaDecimalCulture_UsesInvariantNumbers()
    {
        using var culture = new CultureScope("vi-VN");

        var mix = FilterGraphBuilder.BuildAudioMix(
            [
                new AudioInput("voice.wav", AudioBus.Voice, 0, 1.5),
                new AudioInput("music.mp3", AudioBus.Music, 0, -20.5, Cue(loop: true)),
            ],
            38.0333333,
            duckMusic: true);

        Assert.Contains("volume=1.5dB", mix.Graph);
        Assert.Contains("volume=-20.5dB", mix.Graph);
        Assert.Contains("apad=whole_dur=38.033333,atrim=duration=38.033333[aout]", mix.Graph);
    }

    [Fact]
    public void BuildFinalAudio_NoLoudnessPlan_OnlyResamplesAndTrims()
    {
        Assert.Equal("[2:a]aresample=48000,apad=whole_dur=4,atrim=duration=4[aout]", FilterGraphBuilder.BuildFinalAudio(2, 4, null));
    }

    [Fact]
    public void BuildFinalAudio_GainOnly_AddsVolume()
    {
        Assert.Equal(
            "[2:a]volume=9.7dB,aresample=48000,apad=whole_dur=4,atrim=duration=4[aout]",
            FilterGraphBuilder.BuildFinalAudio(2, 4, new LoudnessPlan(9.7, UsesLimiter: false, LimiterCeilingDb: -2)));
    }

    [Fact]
    public void BuildFinalAudio_ZeroGain_OmitsVolume()
    {
        Assert.Equal(
            "[2:a]aresample=48000,apad=whole_dur=4,atrim=duration=4[aout]",
            FilterGraphBuilder.BuildFinalAudio(2, 4, new LoudnessPlan(0, UsesLimiter: false, LimiterCeilingDb: -2)));
    }

    [Fact]
    public void BuildFinalAudio_GainAndLimiter_AddsLimiterAtLinearCeiling()
    {
        Assert.Equal(
            "[10:a]volume=8.24dB,alimiter=limit=0.7943:attack=2:release=80:level=0:latency=1,aresample=48000,apad=whole_dur=38.033333,atrim=duration=38.033333[aout]",
            FilterGraphBuilder.BuildFinalAudio(10, 38.0333333, new LoudnessPlan(8.24, UsesLimiter: true, LimiterCeilingDb: -2)));
    }

    [Theory]
    [InlineData(-40, "limit=0.0625:")]
    [InlineData(3, "limit=1:")]
    public void BuildFinalAudio_ExtremeCeiling_IsClampedToAlimiterRange(double ceilingDb, string expected)
    {
        Assert.Contains(expected, FilterGraphBuilder.BuildFinalAudio(0, 4, new LoudnessPlan(3, UsesLimiter: true, LimiterCeilingDb: ceilingDb)));
    }

    [Fact]
    public void BuildFinalAudio_CommaDecimalCulture_UsesInvariantNumbers()
    {
        using var culture = new CultureScope("de-DE");

        var chain = FilterGraphBuilder.BuildFinalAudio(1, 2.5, new LoudnessPlan(-3.25, UsesLimiter: true, LimiterCeilingDb: -2));

        Assert.Equal("[1:a]volume=-3.25dB,alimiter=limit=0.7943:attack=2:release=80:level=0:latency=1,aresample=48000,apad=whole_dur=2.5,atrim=duration=2.5[aout]", chain);
    }

    [Fact]
    public void LoudnormMeasureFilter_BrandTargets_FormatsInvariantly()
    {
        using var culture = new CultureScope("de-DE");

        var filter = FilterGraphBuilder.LoudnormMeasureFilter(new TimelineAudio { TargetLufs = -14, TruePeakDb = -1.5, DuckMusicUnderVoice = true });

        Assert.Equal("loudnorm=I=-14:TP=-1.5:LRA=11:print_format=json", filter);
    }
}
