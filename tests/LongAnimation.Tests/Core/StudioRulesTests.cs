using LongAnimation.Core.Json;
using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Validation;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Core;

public sealed class BrandRulesTests
{
    [Fact]
    public void Check_CleanBrand_HasNoIssues() => Issues.AssertNoIssues(Check(TestData.Brand()));

    [Fact]
    public void Check_FilesMissing_ReportsFontsAndSfxButNotFilelessItems()
    {
        using var temp = new TempDirectory("brand");

        var report = Check(TestData.Brand(), temp.Root, checkFiles: true);

        var missing = report.Issues.Where(i => i.Code == "FILE_MISSING").Select(i => i.Path).ToArray();
        Assert.Equal(new[] { "/fonts/0/file", "/fonts/1/file", "/fonts/2/file", "/audio/sfxLibrary/0/file" }, missing);
    }

    [Fact]
    public void Check_FilesPresent_HasNoIssues()
    {
        using var studio = new StudioFixture();

        Issues.AssertNoIssues(Check(TestData.Brand(), studio.Library.BrandDirectory, checkFiles: true));
    }

    [Fact]
    public void Check_DuplicateLibraryIds_AreErrors()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            Fonts = [.. brand.Fonts, brand.Fonts[0]],
            Audio = brand.Audio with { SfxLibrary = [.. brand.Audio.SfxLibrary, brand.Audio.SfxLibrary[0]] },
        };

        var report = Check(brand);

        var paths = report.Issues.Where(i => i.Code == "BRAND_DUPLICATE_ID").Select(i => i.Path).ToArray();
        Assert.Equal(new[] { "/fonts/3/id", "/audio/sfxLibrary/2/id" }, paths);
    }

    [Fact]
    public void Check_MinDurationAboveMax_IsError()
    {
        var brand = TestData.Brand();

        Issues.AssertSingle(Check(brand with { Video = brand.Video with { MinDurationSec = 91 } }), "BRAND_DURATION_RANGE", Severity.Error);
    }

    [Fact]
    public void Check_MinSceneAboveMax_IsError()
    {
        var brand = TestData.Brand();

        Issues.AssertSingle(Check(brand with { Timing = brand.Timing with { MinSceneMs = 9000 } }), "BRAND_TIMING_RANGE", Severity.Error);
    }

    [Theory]
    [InlineData(1000, 920, 64, 160)]
    [InlineData(160, 480, 540, 540)]
    public void Check_SafeAreaCoveringFrame_IsError(int top, int bottom, int left, int right)
    {
        var brand = TestData.Brand();
        brand = brand with { Video = brand.Video with { SafeArea = new SafeArea { Top = top, Bottom = bottom, Left = left, Right = right } } };

        Issues.AssertSingle(Check(brand), "BRAND_SAFE_AREA", Severity.Error);
    }

    [Fact]
    public void Check_CaptionStyleWithUnknownFont_IsError()
    {
        var issue = Issues.AssertSingle(Check(WithStyle("main", TestData.MainCaptionStyle() with { FontId = "comic_sans" })), "BRAND_UNKNOWN_FONT", Severity.Error);

        Assert.Equal("/captionStyles/main/fontId", issue.Path);
    }

    public static TheoryData<string, BrandCaptionStyle, bool> SafeAreaCases => new()
    {
        { "main", TestData.MainCaptionStyle() with { MarginV = 479 }, true },
        { "main", TestData.MainCaptionStyle() with { MarginV = 480 }, false },
        { "title", TestData.TitleCaptionStyle() with { MarginV = 159 }, true },
        { "main", TestData.MainCaptionStyle() with { MarginL = 63 }, true },
        { "main", TestData.MainCaptionStyle() with { MarginR = 159 }, true },
        { "main", TestData.MainCaptionStyle() with { MarginL = 64, MarginR = 160 }, false },
        { "main", TestData.MainCaptionStyle() with { Position = CaptionPosition.Center, MarginV = 0 }, false },
    };

    [Theory]
    [MemberData(nameof(SafeAreaCases))]
    public void Check_CaptionMarginsInsideSafeArea_OrWarns(string key, BrandCaptionStyle style, bool expectWarning)
    {
        var report = Check(WithStyle(key, style));

        if (expectWarning)
        {
            Assert.Equal("/captionStyles/" + key, Issues.AssertSingle(report, "BRAND_CAPTION_OUTSIDE_SAFE_AREA", Severity.Warning).Path);
        }
        else
        {
            Issues.AssertNoIssues(report);
        }
    }

    [Fact]
    public void Check_DefaultsReferencingUnknownPresets_AreErrors()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            Defaults = new BrandDefaults
            {
                CaptionStyle = "subtitle",
                OnScreenTextStyle = "banner",
                Transition = "star_wipe",
                MotionCycle = ["slow_zoom_in", "spin"],
            },
        };

        var report = Check(brand);

        Assert.Equal(
            new[] { "/defaults/captionStyle", "/defaults/onScreenTextStyle" },
            report.Issues.Where(i => i.Code == "BRAND_UNKNOWN_STYLE").Select(i => i.Path).ToArray());
        Assert.Equal("/defaults/transition", Issues.AssertSingle(report, "BRAND_UNKNOWN_TRANSITION", Severity.Error).Path);
        Assert.Equal("/defaults/motionCycle/1", Issues.AssertSingle(report, "BRAND_UNKNOWN_MOTION", Severity.Error).Path);
    }

    [Fact]
    public void Check_MotionPresetLeavingImage_IsWarning()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            MotionPresets = new Dictionary<string, MotionPreset>(brand.MotionPresets) { ["wide_pan"] = TestData.Motion(1, 0.3, 0.5, 1, 0.7, 0.5) },
        };

        var issue = Issues.AssertSingle(Check(brand), "BRAND_MOTION_CLAMPED", Severity.Warning);

        Assert.Equal("/motionPresets/wide_pan", issue.Path);
    }

    [Fact]
    public void Check_NonCutTransitionWithoutDuration_IsError()
    {
        var brand = TestData.Brand();
        brand = brand with
        {
            Transitions = new Dictionary<string, TransitionPreset>(brand.Transitions) { ["instant_fade"] = new TransitionPreset { Type = TransitionType.Fade, DurationMs = 0 } },
        };

        var issue = Issues.AssertSingle(Check(brand), "BRAND_TRANSITION_DURATION", Severity.Error);

        Assert.Equal("/transitions/instant_fade/durationMs", issue.Path);
    }

    private static ValidationReport Check(Brand brand, string? directory = null, bool checkFiles = false)
    {
        var report = new ValidationReport();
        BrandRules.Check(brand, directory ?? TempDirectory.BaseRoot, report.For("brand.json"), checkFiles);
        return report;
    }

    private static Brand WithStyle(string key, BrandCaptionStyle style)
    {
        var brand = TestData.Brand();
        return brand with { CaptionStyles = new Dictionary<string, BrandCaptionStyle>(brand.CaptionStyles) { [key] = style } };
    }
}

public sealed class CharacterRulesTests
{
    [Fact]
    public void Check_CleanCharacterInMatchingFolder_HasNoIssues() => Issues.AssertNoIssues(Check(TestData.Character()));

    [Fact]
    public void Check_FolderNameDifferentFromId_IsError()
    {
        var issue = Issues.AssertSingle(Check(TestData.Character(), "characters/mai/character.json"), "CHARACTER_ID_MISMATCH", Severity.Error);

        Assert.Equal("/id", issue.Path);
    }

    [Fact]
    public void Check_FileNotNamedCharacterJson_SkipsFolderCheck() =>
        Issues.AssertNoIssues(Check(TestData.Character(), "drafts/long.character.json"));

    [Fact]
    public void Check_DuplicateExpressionsAndPoses_AreErrors()
    {
        var character = TestData.Character();
        character = character with
        {
            Expressions = [.. character.Expressions, character.Expressions[0]],
            Poses = [.. character.Poses, character.Poses[1]],
        };

        var report = Check(character);

        Assert.Equal("/expressions/2/id", Issues.AssertSingle(report, "CHARACTER_DUPLICATE_EXPRESSION", Severity.Error).Path);
        Assert.Equal("/poses/2/id", Issues.AssertSingle(report, "CHARACTER_DUPLICATE_POSE", Severity.Error).Path);
    }

    [Fact]
    public void Check_DraftCharacter_IsWarning() =>
        Issues.AssertSingle(Check(TestData.Character() with { Status = CharacterStatus.Draft }), "CHARACTER_DRAFT", Severity.Warning);

    [Fact]
    public void Check_NoReferenceImages_IsWarning() =>
        Issues.AssertSingle(Check(TestData.Character() with { ReferenceImages = [] }), "CHARACTER_NO_REFERENCE", Severity.Warning);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_ReferenceImageFile_IsRequiredWhenCheckingFiles(bool present)
    {
        using var temp = new TempDirectory("character");
        if (present)
        {
            temp.WriteBytes("characters/long/refs/front.png", [1]);
        }

        var report = new ValidationReport();
        CharacterRules.Check(TestData.Character(), temp.Combine("characters/long/character.json"), report.For("character.json"), checkFiles: true);

        if (present)
        {
            Issues.AssertNoIssues(report);
        }
        else
        {
            Assert.Equal("/referenceImages/0/path", Issues.AssertSingle(report, "FILE_MISSING", Severity.Error).Path);
        }
    }

    private static ValidationReport Check(Character character, string relativePath = "characters/long/character.json")
    {
        var report = new ValidationReport();
        CharacterRules.Check(character, Path.Combine(TempDirectory.BaseRoot, relativePath), report.For("character.json"), checkFiles: false);
        return report;
    }
}

public sealed class StudioLibraryTests
{
    [Fact]
    public void Load_ValidStudio_ExposesBrandAndCharacters()
    {
        using var studio = new StudioFixture();

        Issues.AssertNoIssues(studio.LoadReport);
        Assert.Equal("test-brand", studio.Library.Brand.Id);
        Assert.NotNull(studio.Library.FindCharacter(TestData.CharacterId));
        Assert.Null(studio.Library.FindCharacter("mai"));
        Assert.Empty(studio.Library.BrokenCharacterIds);
        Assert.Equal(
            new[] { studio.Temp.Combine("brand/brand.json"), studio.Temp.Combine("characters/long/character.json") },
            studio.Library.LoadedFiles);
    }

    [Fact]
    public void Load_BrokenCharacter_IsReportedAndRemembered()
    {
        using var studio = StudioFixture.Create(brokenCharacter: true);

        Assert.Equal(new[] { "ghost" }, studio.Library.BrokenCharacterIds.ToArray());
        var issue = Issues.AssertSingle(studio.LoadReport, "JSON_PARSE", Severity.Error);
        Assert.Equal(studio.Temp.Combine("characters/ghost/character.json"), issue.File);
        Assert.NotNull(studio.Library.FindCharacter(TestData.CharacterId));
    }

    [Fact]
    public void Load_BrandFailingSchema_ReturnsNull()
    {
        using var temp = new TempDirectory("studio");
        temp.WriteText("brand/brand.json", "{ \"schemaVersion\": 1 }");
        var report = new ValidationReport();

        Assert.Null(StudioLibrary.Load(temp.Root, report, checkFiles: false));
        Issues.AssertHas(report, "SCHEMA", Severity.Error);
    }

    [Fact]
    public void Load_BrandFailingRules_ReturnsNull()
    {
        using var temp = new TempDirectory("studio");
        var brand = TestData.Brand();
        StudioJson.WriteFile(temp.Combine("brand/brand.json"), brand with { Defaults = brand.Defaults with { CaptionStyle = "subtitle" } });
        var report = new ValidationReport();

        Assert.Null(StudioLibrary.Load(temp.Root, report, checkFiles: false));
        Issues.AssertSingle(report, "BRAND_UNKNOWN_STYLE", Severity.Error);
    }

    [Fact]
    public void Load_TwoFoldersWithSameCharacterId_KeepsFirstAndReportsSecond()
    {
        using var studio = new StudioFixture();
        var copy = studio.Temp.Combine("characters/long2/character.json");
        StudioJson.WriteFile(copy, TestData.Character());
        var report = new ValidationReport();

        var library = StudioLibrary.Load(studio.Root, report, checkFiles: false);

        Assert.NotNull(library);
        Assert.Equal(studio.Temp.Combine("characters/long/character.json"), library.Characters[TestData.CharacterId].FilePath);
        Assert.All(report.Issues, i => Assert.Equal(copy, i.File));
        Issues.AssertSingle(report, "CHARACTER_DUPLICATE_ID", Severity.Error);
        Issues.AssertSingle(report, "CHARACTER_ID_MISMATCH", Severity.Error);
    }

    [Fact]
    public void FindRoot_NestedPath_WalksUpToFolderWithBrand()
    {
        using var studio = new StudioFixture();

        Assert.Equal(studio.Root, StudioLibrary.FindRoot(studio.Temp.Combine("stories/ep01/story.json")));
        Assert.Equal(studio.Root, StudioLibrary.FindRoot(studio.Temp.Combine("brand/brand.json")));
    }

    [Fact]
    public void FindRoot_OutsideAnyStudio_ReturnsNull()
    {
        using var temp = new TempDirectory("nostudio");

        Assert.Null(StudioLibrary.FindRoot(temp.Combine("story.json")));
    }

    [Fact]
    public void ResolveBrandFile_RelativePath_IsInsideBrandFolder()
    {
        using var studio = new StudioFixture();

        Assert.Equal(studio.Temp.Combine("brand/fonts/caption.ttf"), studio.Library.ResolveBrandFile("fonts/caption.ttf"));
    }

    [Fact]
    public void SchemaReference_SchemaFolderPresent_IsRelativeForwardSlashPath()
    {
        using var studio = new StudioFixture();
        studio.Temp.WriteText("schemas/story.schema.json", "{}");

        var reference = StudioLibrary.SchemaReference(studio.Root, studio.Temp.CreateDirectory("stories/ep01"), DocumentKind.Story);

        Assert.Equal("../../schemas/story.schema.json", reference);
    }

    [Fact]
    public void SchemaReference_NoSchemaFolder_FallsBackToSchemaUri()
    {
        using var studio = new StudioFixture();

        Assert.Equal(SchemaValidator.SchemaUri(DocumentKind.Timeline), StudioLibrary.SchemaReference(studio.Root, studio.Root, DocumentKind.Timeline));
        Assert.Equal(SchemaValidator.SchemaUri(DocumentKind.Timeline), StudioLibrary.SchemaReference(null, studio.Root, DocumentKind.Timeline));
    }
}

public sealed class StudioValidatorTests
{
    [Fact]
    public void ValidatePath_StoryInsideStudio_ChecksItAgainstTheLibrary()
    {
        using var studio = new StudioFixture();
        studio.Temp.WriteBytes("characters/long/refs/front.png", [1]);
        var story = studio.Temp.Combine("stories/ep01/story.json");
        StudioJson.WriteFile(story, TestData.CleanStory() with { MusicId = "light_comedy" });
        var report = new ValidationReport();

        new StudioValidator(report, checkFiles: true).ValidatePath(story);

        var issue = Issues.AssertSingle(report, "STORY_MUSIC_NO_FILE", Severity.Warning);
        Assert.Equal(story, issue.File);
        Assert.Single(report.Issues);
    }

    [Fact]
    public void ValidatePath_StoryOutsideStudio_IsError()
    {
        using var temp = new TempDirectory("nostudio");
        var story = temp.Combine("story.json");
        StudioJson.WriteFile(story, TestData.CleanStory());
        var report = new ValidationReport();

        new StudioValidator(report, checkFiles: false).ValidatePath(story);

        Issues.AssertSingle(report, "STUDIO_NOT_FOUND", Severity.Error);
    }

    [Fact]
    public void ValidatePath_StoryWithBrokenBrand_IsErrorOnBoth()
    {
        using var temp = new TempDirectory("studio");
        var brand = TestData.Brand();
        StudioJson.WriteFile(temp.Combine("brand/brand.json"), brand with { Defaults = brand.Defaults with { Transition = "star_wipe" } });
        var story = temp.Combine("stories/ep01/story.json");
        StudioJson.WriteFile(story, TestData.CleanStory());
        var report = new ValidationReport();

        new StudioValidator(report, checkFiles: false).ValidatePath(story);

        Assert.Equal(story, Issues.AssertSingle(report, "STUDIO_INVALID", Severity.Error).File);
        Issues.AssertSingle(report, "BRAND_UNKNOWN_TRANSITION", Severity.Error);
    }

    [Fact]
    public void ValidatePath_UnrecognisedJson_IsError()
    {
        using var temp = new TempDirectory("validator");
        var notes = temp.WriteText("notes.json", "{ \"hello\": 1 }");
        var report = new ValidationReport();

        new StudioValidator(report, checkFiles: false).ValidatePath(notes);

        Issues.AssertSingle(report, "UNKNOWN_DOCUMENT", Severity.Error);
    }

    [Fact]
    public void ValidatePath_MissingPath_IsError()
    {
        var report = new ValidationReport();

        new StudioValidator(report, checkFiles: false).ValidatePath(Path.Combine(TempDirectory.BaseRoot, "missing-" + Guid.NewGuid().ToString("N")));

        Issues.AssertSingle(report, "FILE_MISSING", Severity.Error);
    }

    [Fact]
    public void ValidatePath_StudioFolder_SkipsOutputAndHiddenFoldersAndValidatesLibraryOnce()
    {
        using var studio = StudioFixture.Create(character: TestData.Character() with { Status = CharacterStatus.Draft });
        StudioJson.WriteFile(studio.Temp.Combine("stories/ep01/story.json"), TestData.CleanStory());
        StudioJson.WriteFile(studio.Temp.Combine("stories/ep01/timeline.json"), TestData.Timeline());
        studio.Temp.WriteText("stories/ep01/output/timeline.json", "{ broken");
        studio.Temp.WriteText(".cache/story.json", "{ broken");
        studio.Temp.WriteText("schemas/story.schema.json", "{ broken");
        studio.Temp.WriteText("stories/ep01/prompts.json", "{ \"anything\": true }");
        var report = new ValidationReport();
        var validator = new StudioValidator(report, checkFiles: false);

        validator.ValidatePath(studio.Root);
        validator.ValidatePath(studio.Temp.Combine("brand/brand.json"));
        validator.ValidatePath(studio.Temp.Combine("characters/long/character.json"));
        validator.ValidatePath(studio.Temp.Combine("stories/ep01/story.json"));

        Issues.AssertSingle(report, "CHARACTER_DRAFT", Severity.Warning);
        Assert.Single(report.Issues);
        Assert.Equal(4, validator.DocumentCount);
    }

    [Fact]
    public void ValidatePath_CharacterOutsideStudio_IsValidatedStandalone()
    {
        using var temp = new TempDirectory("standalone");
        var file = temp.Combine("characters/mai/character.json");
        StudioJson.WriteFile(file, TestData.Character());
        var report = new ValidationReport();

        new StudioValidator(report, checkFiles: false).ValidatePath(file);

        Assert.Equal(file, Issues.AssertSingle(report, "CHARACTER_ID_MISMATCH", Severity.Error).File);
    }
}
