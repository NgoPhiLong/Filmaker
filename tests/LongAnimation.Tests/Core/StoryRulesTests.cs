using LongAnimation.Core.Models;
using LongAnimation.Core.Validation;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Core;

public sealed class StoryRulesTests(StudioFixture studio) : IClassFixture<StudioFixture>
{
    [Fact]
    public void Check_CleanStory_HasNoIssues() => Issues.AssertNoIssues(Check(TestData.CleanStory()));

    [Fact]
    public void Check_UnknownCastMember_IsError()
    {
        var story = TestData.CleanStory() with { Cast = [TestData.CharacterId, "mai"] };

        var issue = Issues.AssertSingle(Check(story), "STORY_UNKNOWN_CHARACTER", Severity.Error);

        Assert.Equal("/cast/1", issue.Path);
    }

    [Fact]
    public void Check_CharacterThatFailedToLoad_IsNotReportedAgain()
    {
        using var broken = StudioFixture.Create(brokenCharacter: true);
        var story = TestData.CleanStory() with { Cast = [TestData.CharacterId, "ghost"] };
        var report = new ValidationReport();

        StoryRules.Check(story, broken.Library, report.For("story.json"));

        Assert.Contains("ghost", broken.Library.BrokenCharacterIds);
        Issues.AssertHas(broken.LoadReport, "JSON_PARSE", Severity.Error);
        Issues.AssertLacks(report, "STORY_UNKNOWN_CHARACTER");
    }

    [Fact]
    public void Check_DuplicateSceneId_IsError()
    {
        var issue = Issues.AssertSingle(Check(WithScene(2, s => s with { Id = "s02" })), "STORY_DUPLICATE_SCENE", Severity.Error);

        Assert.Equal("/scenes/2/id", issue.Path);
    }

    [Fact]
    public void Check_UnknownMusic_IsError() =>
        Issues.AssertSingle(Check(TestData.CleanStory() with { MusicId = "epic_trailer" }), "STORY_UNKNOWN_MUSIC", Severity.Error);

    [Fact]
    public void Check_MusicWithoutFile_IsWarning() =>
        Issues.AssertSingle(Check(TestData.CleanStory() with { MusicId = "light_comedy" }), "STORY_MUSIC_NO_FILE", Severity.Warning);

    [Fact]
    public void Check_MusicWithFile_IsAccepted()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            Audio = brand.Audio with { MusicLibrary = [new LibraryItem { Id = "light_comedy", Description = "Nhạc", File = "audio/music/light.mp3" }] },
        };
        using var withMusic = StudioFixture.Create(brand: brand);
        var report = new ValidationReport();

        StoryRules.Check(TestData.CleanStory() with { MusicId = "light_comedy" }, withMusic.Library, report.For("story.json"));

        Issues.AssertNoIssues(report);
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(30, false)]
    [InlineData(90, false)]
    [InlineData(91, true)]
    public void Check_TargetDuration_MustBeInsideBrandRange(double targetSec, bool expectError)
    {
        var story = TestData.CleanStory() with { Format = new StoryFormat { AspectRatio = "9:16", TargetDurationSec = targetSec } };

        var report = Check(story);

        if (expectError)
        {
            Issues.AssertSingle(report, "STORY_TARGET_DURATION", Severity.Error);
        }
        else
        {
            Issues.AssertLacks(report, "STORY_TARGET_DURATION");
        }
    }

    [Fact]
    public void Check_LanguageDifferentFromBrand_IsWarning() =>
        Issues.AssertSingle(Check(TestData.CleanStory() with { Language = "en-US" }), "STORY_LANGUAGE", Severity.Warning);

    [Fact]
    public void Check_LanguageInDifferentCase_IsAccepted() =>
        Issues.AssertNoIssues(Check(TestData.CleanStory() with { Language = "VI-vn" }));

    [Fact]
    public void Check_UnknownMotion_IsError()
    {
        var issue = Issues.AssertSingle(Check(WithScene(1, s => s with { Motion = "spin" })), "STORY_UNKNOWN_MOTION", Severity.Error);

        Assert.Equal("/scenes/1/motion", issue.Path);
    }

    [Fact]
    public void Check_KnownMotionAndTransition_AreAccepted() =>
        Issues.AssertNoIssues(Check(WithScene(1, s => s with { Motion = "pan_right", TransitionIn = "quick_fade" })));

    [Fact]
    public void Check_UnknownTransition_IsError()
    {
        var issue = Issues.AssertSingle(Check(WithScene(1, s => s with { TransitionIn = "star_wipe" })), "STORY_UNKNOWN_TRANSITION", Severity.Error);

        Assert.Equal("/scenes/1/transitionIn", issue.Path);
    }

    [Fact]
    public void Check_TransitionIntoFirstScene_IsWarning() =>
        Issues.AssertSingle(Check(WithScene(0, s => s with { TransitionIn = "quick_fade" })), "STORY_FIRST_TRANSITION", Severity.Warning);

    [Fact]
    public void Check_UnknownTransitionOnFirstScene_IsOnlyReportedAsUnknown()
    {
        var report = Check(WithScene(0, s => s with { TransitionIn = "star_wipe" }));

        Issues.AssertSingle(report, "STORY_UNKNOWN_TRANSITION", Severity.Error);
        Issues.AssertLacks(report, "STORY_FIRST_TRANSITION");
    }

    [Theory]
    [InlineData("boom", "STORY_UNKNOWN_SFX", Severity.Error)]
    [InlineData("record_scratch", "STORY_SFX_NO_FILE", Severity.Warning)]
    public void Check_SfxNotUsableFromLibrary_IsReported(string sfxId, string code, Severity severity)
    {
        var story = WithScene(1, s => s with { Sfx = [new SceneSfx { Id = "pop", AtSec = 0.5 }, new SceneSfx { Id = sfxId, AtSec = 1 }] });

        var issue = Issues.AssertSingle(Check(story), code, severity);

        Assert.Equal("/scenes/1/sfx/1/id", issue.Path);
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public void Check_SceneLongerThanBrandMaximum_IsWarning(double estimatedSec, bool expectWarning)
    {
        var report = Check(WithScene(1, s => s with { EstimatedDurationSec = estimatedSec }));

        if (expectWarning)
        {
            Assert.Equal("/scenes/1", Issues.AssertSingle(report, "STORY_SCENE_TOO_LONG", Severity.Warning).Path);
        }
        else
        {
            Issues.AssertNoIssues(report);
        }
    }

    [Fact]
    public void Check_LongDialogue_EstimatesFromSpeechNotDeclaredDuration()
    {
        var longLine = TestData.Line("Hôm nay là ngày lương về, mình đi uống trà sữa, ăn lẩu, mua giày mới, rồi tối về nằm nhìn số dư tài khoản mà khóc thầm vì tiền nhà chưa đóng.");

        var report = Check(WithScene(1, s => s with { EstimatedDurationSec = 3, Dialogue = [longLine] }));

        Issues.AssertSingle(report, "STORY_SCENE_TOO_LONG", Severity.Warning);
    }

    [Fact]
    public void Check_HookLongerThanBrandMaximum_IsWarning() =>
        Issues.AssertSingle(Check(WithScene(0, _ => TestData.Scene("s01", Beat.Hook, 3.5))), "STORY_HOOK_TOO_LONG", Severity.Warning);

    [Fact]
    public void Check_FirstSceneNotHook_IsWarning()
    {
        var report = Check(WithScene(0, _ => TestData.Scene("s01", Beat.Setup, 3.5)));

        Issues.AssertSingle(report, "STORY_HOOK_FIRST", Severity.Warning);
        Issues.AssertLacks(report, "STORY_HOOK_TOO_LONG");
    }

    [Fact]
    public void Check_NoCtaScene_IsWarning() =>
        Issues.AssertSingle(Check(WithScene(4, s => s with { Beat = Beat.Punchline })), "STORY_NO_CTA", Severity.Warning);

    [Theory]
    [InlineData(30, false)]
    [InlineData(37, false)]
    [InlineData(38, true)]
    [InlineData(60, true)]
    public void Check_EstimatedTotalFarFromTarget_IsWarning(double targetSec, bool expectWarning)
    {
        // CleanStory is estimated at 29.967 s, so the 20 % tolerance is crossed at a target of ≈ 37.46 s.
        var story = TestData.CleanStory() with { Format = new StoryFormat { AspectRatio = "9:16", TargetDurationSec = targetSec } };

        var report = Check(story);

        if (expectWarning)
        {
            Issues.AssertSingle(report, "STORY_DURATION_DRIFT", Severity.Warning);
        }
        else
        {
            Issues.AssertNoIssues(report);
        }
    }

    [Fact]
    public void Check_OnScreenCharacterNotInCast_IsError()
    {
        var story = WithScene(1, s => s with { Characters = [TestData.OnScreen() with { CharacterId = "mai" }] });

        var issue = Issues.AssertSingle(Check(story), "STORY_CHARACTER_NOT_IN_CAST", Severity.Error);

        Assert.Equal("/scenes/1/characters/0/characterId", issue.Path);
    }

    [Fact]
    public void Check_UnknownExpression_IsError()
    {
        var issue = Issues.AssertSingle(Check(WithScene(1, s => s with { Characters = [TestData.OnScreen("angry")] })), "STORY_UNKNOWN_EXPRESSION", Severity.Error);

        Assert.Equal("/scenes/1/characters/0/expression", issue.Path);
    }

    [Fact]
    public void Check_UnknownPose_IsError() =>
        Issues.AssertSingle(Check(WithScene(1, s => s with { Characters = [TestData.OnScreen(pose: "flying")] })), "STORY_UNKNOWN_POSE", Severity.Error);

    [Fact]
    public void Check_KnownExpressionAndPose_AreAccepted() =>
        Issues.AssertNoIssues(Check(WithScene(1, s => s with { Characters = [TestData.OnScreen("shocked", "holding_cup", StagePosition.Left)] })));

    [Fact]
    public void Check_SpeakerNotInCast_IsError()
    {
        var story = WithScene(0, s => s with { Dialogue = [TestData.Line("Ủa... lương mới về hôm qua mà?", "mai")] });

        var issue = Issues.AssertSingle(Check(story), "STORY_UNKNOWN_SPEAKER", Severity.Error);

        Assert.Equal("/scenes/0/dialogue/0/speaker", issue.Path);
    }

    [Fact]
    public void Check_NarratorNotCastOrOnScreen_IsAccepted()
    {
        var story = WithScene(0, s => s with { Characters = [], Dialogue = [TestData.Line("Ủa... lương mới về hôm qua mà?", Story.Narrator)] });

        Issues.AssertNoIssues(Check(story));
    }

    [Fact]
    public void Check_CastMemberSpeakingOffScreen_IsWarning()
    {
        var issue = Issues.AssertSingle(Check(WithScene(0, s => s with { Characters = [] })), "STORY_SPEAKER_OFFSCREEN", Severity.Warning);

        Assert.Equal("/scenes/0/dialogue/0/speaker", issue.Path);
    }

    [Fact]
    public void Check_AnyIssue_IsAttributedToStoryFile()
    {
        var report = Check(TestData.CleanStory() with { Cast = ["mai"], MusicId = "nope", Language = "en" });

        Assert.NotEmpty(report.Issues);
        Assert.All(report.Issues, i => Assert.Equal("story.json", i.File));
    }

    private ValidationReport Check(Story story)
    {
        var report = new ValidationReport();
        StoryRules.Check(story, studio.Library, report.For("story.json"));
        return report;
    }

    private static Story WithScene(int index, Func<StoryScene, StoryScene> change)
    {
        var story = TestData.CleanStory();
        var scenes = story.Scenes.ToArray();
        scenes[index] = change(scenes[index]);
        return story with { Scenes = scenes };
    }
}
