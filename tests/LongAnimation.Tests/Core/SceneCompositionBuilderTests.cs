using System.Text.Json;
using LongAnimation.Core.Json;
using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;
using LongAnimation.Core.Validation;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Core;

public sealed class SceneCompositionBuilderTests
{
    [Fact]
    public void Build_FullBodyUsesPoseAndWarnsThatExpressionIsNotCombined()
    {
        var scene = TestData.Scene("s01", Beat.Hook, 2) with
        {
            BackgroundId = "bedroom",
            Characters = [TestData.OnScreen("shocked", "holding_cup", StagePosition.Right)],
        };
        var report = new ValidationReport();

        var result = SceneCompositionBuilder.Build(scene, RepoPaths.Studio, TestData.Brand().Video, report.For("story.json"), "/scenes/0");

        Assert.NotNull(result);
        Assert.EndsWith(Path.Combine("backgrounds", "bedroom.jpg"), result.BackgroundPath);
        Assert.Equal(0.89, result.FloorFraction);
        var layer = Assert.Single(result.Layers);
        Assert.EndsWith(Path.Combine("poses", "holding_cup.png"), layer.ImagePath);
        Assert.Equal(StagePosition.Right, layer.Position);
        Assert.False(layer.IsFace);
        Issues.AssertHas(report, "BUILD_COMPOSE_EXPRESSION", Severity.Warning);
        Issues.AssertHas(report, "BUILD_COMPOSE_APPROXIMATION", Severity.Warning);
        Issues.AssertNoErrors(report);
    }

    [Fact]
    public void Build_CloseUpUsesExpressionAndReportsPoseAndAlias()
    {
        var scene = TestData.Scene("s01", Beat.Hook, 2) with
        {
            BackgroundId = "plain",
            Camera = CameraShot.CloseUp,
            Characters = [TestData.OnScreen("excited", "holding_cup")],
        };
        var report = new ValidationReport();
        var result = SceneCompositionBuilder.Build(scene, RepoPaths.Studio, TestData.Brand().Video, report.For("story.json"), "/scenes/0");

        Assert.NotNull(result);
        Assert.Null(result.BackgroundPath);
        var layer = Assert.Single(result.Layers);
        Assert.True(layer.IsFace);
        Assert.EndsWith(Path.Combine("expressions", "happy.png"), layer.ImagePath);
        Issues.AssertHas(report, "BUILD_COMPOSE_POSE", Severity.Warning);
        Issues.AssertHas(report, "BUILD_COMPOSE_EXPRESSION", Severity.Warning);
        Issues.AssertNoErrors(report);
    }

    [Fact]
    public void Build_InfersKnownLocationsAndRejectsUnknownOnes()
    {
        var scene = TestData.Scene("s01", Beat.Hook, 2) with { Location = "Small bedroom", Characters = [] };
        var report = new ValidationReport();
        var result = SceneCompositionBuilder.Build(scene, RepoPaths.Studio, TestData.Brand().Video, report.For("story.json"), "/scenes/0");
        Assert.NotNull(result);
        Assert.EndsWith("bedroom.jpg", result.BackgroundPath);
        Issues.AssertHas(report, "BUILD_BACKGROUND_INFERRED", Severity.Warning);

        var missing = new ValidationReport();
        Assert.Null(SceneCompositionBuilder.Build(scene with { Location = "a cave" }, RepoPaths.Studio, TestData.Brand().Video, missing.For("story.json"), "/scenes/0"));
        Issues.AssertHas(missing, "BUILD_BACKGROUND_UNKNOWN", Severity.Error);
    }

    [Fact]
    public void Build_RejectsMissingAssetsAndUnsupportedCharacters()
    {
        using var temp = new TempDirectory();
        var scene = TestData.Scene("s01", Beat.Hook, 2) with { BackgroundId = "bedroom" };
        var report = new ValidationReport();
        Assert.Null(SceneCompositionBuilder.Build(scene, temp.Root, TestData.Brand().Video, report.For("story.json"), "/scenes/0"));
        Issues.AssertHas(report, "BUILD_BACKGROUND_MISSING", Severity.Error);

        var other = scene with { BackgroundId = "plain", Characters = [TestData.OnScreen() with { CharacterId = "other" }] };
        var report2 = new ValidationReport();
        Assert.Null(SceneCompositionBuilder.Build(other, temp.Root, TestData.Brand().Video, report2.For("story.json"), "/scenes/0"));
        Issues.AssertHas(report2, "BUILD_COMPOSE_CHARACTER", Severity.Error);
    }

    [Fact]
    public void DesignLibrary_AllSpritesHaveCharacterBibleEntries()
    {
        var character = JsonSerializer.Deserialize<Character>(File.ReadAllText(RepoPaths.CharacterJson), StudioJson.Options);
        Assert.NotNull(character);
        var root = Path.Combine(RepoPaths.Studio, "visuals", "characters", "long");
        var faces = Directory.GetFiles(Path.Combine(root, "expressions"), "*.png");
        var poses = Directory.GetFiles(Path.Combine(root, "poses"), "*.png");
        Assert.Equal(24, faces.Length);
        Assert.Equal(30, poses.Length);
        Assert.All(faces, path => Assert.Contains(character.Expressions, entry => entry.Id == Path.GetFileNameWithoutExtension(path)));
        Assert.All(poses, path => Assert.Contains(character.Poses, entry => entry.Id == Path.GetFileNameWithoutExtension(path)));
    }
}
