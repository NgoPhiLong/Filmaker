using System.Text.Json;
using System.Text.Json.Nodes;
using Filmaker.Core.Json;
using Filmaker.Core.Models;
using Filmaker.Core.Studio;
using Filmaker.Core.Validation;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

/// <summary>Whatever the C# models write must satisfy the JSON Schemas and read back identically.</summary>
public sealed class SchemaRoundTripTests
{
    [Fact]
    public void Serialize_Brand_RoundTripsThroughSchema() => AssertRoundTrip(TestData.Brand(), DocumentKind.Brand);

    [Fact]
    public void Serialize_Character_RoundTripsThroughSchema() => AssertRoundTrip(TestData.Character(), DocumentKind.Character);

    [Fact]
    public void Serialize_Story_RoundTripsThroughSchema() => AssertRoundTrip(TestData.CleanStory(), DocumentKind.Story);

    [Fact]
    public void Serialize_Timeline_RoundTripsThroughSchema() => AssertRoundTrip(TestData.Timeline(), DocumentKind.Timeline);

    [Fact]
    public void Serialize_KaraokeTimeline_RoundTripsThroughSchema() => AssertRoundTrip(TestData.KaraokeTimeline(), DocumentKind.Timeline);

    [Fact]
    public void Serialize_AnimatedTimeline_RoundTripsThroughSchema() => AssertRoundTrip(TestData.AnimatedTimeline(), DocumentKind.Timeline);

    [Fact]
    public void Serialize_AnimatedStory_RoundTripsWithSnakeCasePresets()
    {
        AssertRoundTrip(TestData.AnimatedStory(), DocumentKind.Story);

        var json = StudioJson.Serialize(TestData.AnimatedStory());
        Assert.Contains("\"animateIn\": \"slide_up\"", json);
        Assert.Contains("\"animateOut\": \"slide_left\"", json);
    }

    [Fact]
    public void Serialize_BrandWithLayerAnimationMs_RoundTripsThroughSchema()
    {
        var brand = TestData.Brand();

        AssertRoundTrip(brand with { Timing = brand.Timing with { LayerAnimationMs = 0 } }, DocumentKind.Brand);
    }

    [Fact]
    public void Serialize_BrandWithHighlight_RoundTripsThroughSchema()
    {
        var brand = TestData.Brand();
        var main = brand.CaptionStyles[brand.Defaults.CaptionStyle];
        brand = brand with
        {
            CaptionStyles = new Dictionary<string, BrandCaptionStyle>(brand.CaptionStyles) { [brand.Defaults.CaptionStyle] = main with { HighlightColor = "#FFD60A" } },
        };

        AssertRoundTrip(brand, DocumentKind.Brand);
    }

    [Fact]
    public void Serialize_Story_UsesCamelCaseSnakeCaseEnumsAndOmitsNulls()
    {
        var json = StudioJson.Serialize(TestData.CleanStory());

        Assert.Contains("\"targetDurationSec\": 30", json);
        Assert.Contains("\"camera\": \"medium_shot\"", json);
        Assert.Contains("\"beat\": \"cta\"", json);
        Assert.DoesNotContain("\"musicId\"", json);
        Assert.DoesNotContain("\\u", json);
        Assert.DoesNotContain("\r", json);
        Assert.EndsWith("}\n", json);
    }

    private static void AssertRoundTrip<T>(T value, DocumentKind kind) where T : class
    {
        var json = StudioJson.Serialize(value);
        var report = new ValidationReport();

        var parsed = DocumentLoader.Parse<T>(json, kind, report.For(null));

        Issues.AssertNoIssues(report);
        Assert.NotNull(parsed);
        Assert.Equal(json, StudioJson.Serialize(parsed));
    }
}

/// <summary>The documents shipped in <c>studio/</c> must stay valid (errors only: drafts may warn).</summary>
public sealed class RepoDocumentTests
{
    [Fact]
    public void Load_RepoStudio_HasNoErrorsWithFilesPresent()
    {
        var report = new ValidationReport();

        var library = StudioLibrary.Load(RepoPaths.Studio, report, checkFiles: true);

        Issues.AssertNoErrors(report);
        Assert.NotNull(library);
        Assert.NotNull(library.FindCharacter(TestData.CharacterId));
        Assert.True(File.Exists(RepoPaths.CaptionFont), "Missing caption font " + RepoPaths.CaptionFont);
    }

    [Fact]
    public void ValidateStory_ExampleStory_HasNoErrors()
    {
        var report = new ValidationReport();

        var story = new StudioValidator(report, checkFiles: true).ValidateStory(RepoPaths.ExampleStory);

        Issues.AssertNoErrors(report);
        Assert.NotNull(story);
        Assert.Equal("9:16", story.Format.AspectRatio);
    }

    [Fact]
    public void ValidateTimeline_ExampleTimeline_HasNoErrors()
    {
        // Timeline assets are generated (git-ignored), so only the document itself is checked here.
        var report = new ValidationReport();

        var timeline = new StudioValidator(report, checkFiles: false).ValidateTimeline(RepoPaths.ExampleTimeline);

        Issues.AssertNoErrors(report);
        Assert.NotNull(timeline);
        Assert.Equal(timeline.Scenes[^1].EndMs, timeline.DurationMs);
    }

    [Fact]
    public void ValidatePath_RepoStudioFolder_HasNoErrors()
    {
        var report = new ValidationReport();
        var validator = new StudioValidator(report, checkFiles: false);

        validator.ValidatePath(RepoPaths.Studio);

        Issues.AssertNoErrors(report);
        Assert.True(validator.DocumentCount >= 4, $"Only {validator.DocumentCount} documents were validated.");
    }

    [Theory]
    [InlineData(DocumentKind.Brand)]
    [InlineData(DocumentKind.Character)]
    [InlineData(DocumentKind.Story)]
    [InlineData(DocumentKind.Timeline)]
    public void SchemaFile_AnyKind_DeclaresIdUsedToLoadIt(DocumentKind kind)
    {
        var path = Path.Combine(RepoPaths.Studio, StudioLibrary.SchemasFolder, SchemaValidator.SchemaFileName(kind));
        using var document = JsonDocument.Parse(File.ReadAllText(path));

        Assert.Equal(SchemaValidator.SchemaUri(kind), document.RootElement.GetProperty("$id").GetString());
    }
}

public sealed class SchemaRejectionTests
{
    [Fact]
    public void Parse_UnknownRootProperty_IsRejected()
    {
        var story = StoryJson();
        story["titel"] = "typo";

        AssertSchemaErrorAt(ParseInvalid<Story>(story, DocumentKind.Story), "/titel");
    }

    [Fact]
    public void Parse_UnknownNestedProperty_IsRejected()
    {
        var story = StoryJson();
        story["scenes"]![0]!["beatt"] = "hook";

        AssertSchemaErrorAt(ParseInvalid<Story>(story, DocumentKind.Story), "/scenes/0/beatt");
    }

    [Fact]
    public void Parse_MissingRequiredProperty_IsRejected()
    {
        var story = StoryJson();
        story.Remove("title");

        var report = ParseInvalid<Story>(story, DocumentKind.Story);

        Assert.Contains(report.Issues, i => i.Code == "SCHEMA" && i.Message.Contains("title", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/scenes/0/beat", "\"intro\"")]
    [InlineData("/scenes/0/beat", "0")]
    [InlineData("/scenes/0/camera", "\"MediumShot\"")]
    [InlineData("/format/targetDurationSec", "\"30\"")]
    [InlineData("/format/targetDurationSec", "301")]
    [InlineData("/format/aspectRatio", "\"16:9\"")]
    [InlineData("/schemaVersion", "\"1\"")]
    [InlineData("/id", "\"Test Story\"")]
    [InlineData("/language", "\"vietnamese\"")]
    [InlineData("/scenes/0/dialogue/0/text", "\"   \"")]
    [InlineData("/scenes/0/dialogue/0/speed", "3")]
    [InlineData("/scenes", "[]")]
    public void Parse_StoryValueOutsideSchema_IsRejected(string pointer, string valueJson)
    {
        var story = StoryJson();
        Set(story, pointer, JsonNode.Parse(valueJson));

        AssertSchemaErrorAt(ParseInvalid<Story>(story, DocumentKind.Story), pointer);
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("assets/../../outside.png")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("assets\\images\\s1.png")]
    [InlineData(".hidden/s1.png")]
    [InlineData("")]
    public void Parse_AssetPathOutsideTimelineFolder_IsRejected(string path)
    {
        var timeline = TimelineJson();
        timeline["assets"]![1]!["path"] = path;

        AssertSchemaErrorAt(ParseInvalid<Timeline>(timeline, DocumentKind.Timeline), "/assets/1/path");
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    [InlineData("FFF8E7")]
    public void Parse_NonHexColor_IsRejected(string color)
    {
        var timeline = TimelineJson();
        timeline["canvas"]!["background"] = color;

        AssertSchemaErrorAt(ParseInvalid<Timeline>(timeline, DocumentKind.Timeline), "/canvas/background");
    }

    [Fact]
    public void Parse_EightDigitHexColor_IsAccepted()
    {
        var timeline = TimelineJson();
        timeline["canvas"]!["background"] = "#FFF8E7CC";
        var report = new ValidationReport();

        var parsed = DocumentLoader.Parse<Timeline>(timeline.ToJsonString(), DocumentKind.Timeline, report.For(null));

        Issues.AssertNoIssues(report);
        Assert.Equal("#FFF8E7CC", parsed!.Canvas.Background);
    }

    [Theory]
    [InlineData("{ \"schemaVersion\": 1, }")]
    [InlineData("{ /* comment */ \"schemaVersion\": 1 }")]
    [InlineData("not json")]
    [InlineData("")]
    public void Parse_MalformedJson_ReportsJsonParse(string json)
    {
        var report = new ValidationReport();

        var story = DocumentLoader.Parse<Story>(json, DocumentKind.Story, report.For("story.json"));

        Assert.Null(story);
        var issue = Issues.AssertSingle(report, "JSON_PARSE", Severity.Error);
        Assert.Equal("story.json", issue.File);
    }

    [Fact]
    public void Load_MissingFile_ReportsFileMissing()
    {
        var report = new ValidationReport();
        var path = Path.Combine(TempDirectory.BaseRoot, "does-not-exist", "story.json");

        var story = DocumentLoader.Load<Story>(path, DocumentKind.Story, report.For(path));

        Assert.Null(story);
        Issues.AssertSingle(report, "FILE_MISSING", Severity.Error);
    }

    private static JsonObject StoryJson() => JsonNode.Parse(StudioJson.Serialize(TestData.CleanStory()))!.AsObject();

    [Theory]
    [InlineData("/scenes/0/presentation/elements/0/animateIn", "\"move\"")]
    [InlineData("/scenes/0/presentation/beats/1/animateOut", "\"pop\"")]
    [InlineData("/scenes/0/presentation/beats/0/animateIn", "\"zoom\"")]
    public void Parse_AnimationPresetOutsideSchema_IsRejected(string pointer, string valueJson)
    {
        var story = JsonNode.Parse(StudioJson.Serialize(TestData.AnimatedStory()))!.AsObject();
        Set(story, pointer, JsonNode.Parse(valueJson));

        AssertSchemaErrorAt(ParseInvalid<Story>(story, DocumentKind.Story), pointer);
    }

    [Theory]
    [InlineData("/scenes/0/overlays/0/animation", "{}")]
    [InlineData("/scenes/0/overlays/0/animation/x", "[]")]
    [InlineData("/scenes/0/overlays/0/animation/x/1/easing", "\"bounce\"")]
    [InlineData("/scenes/0/overlays/0/animation/x/0/atMs", "-1")]
    [InlineData("/scenes/0/captions/0/animation/rotate", "[]")]
    public void Parse_LayerAnimationOutsideSchema_IsRejected(string pointer, string valueJson)
    {
        var timeline = JsonNode.Parse(StudioJson.Serialize(TestData.AnimatedTimeline()))!.AsObject();
        Set(timeline, pointer, JsonNode.Parse(valueJson));

        AssertSchemaErrorAt(ParseInvalid<Timeline>(timeline, DocumentKind.Timeline), pointer);
    }

    private static JsonObject TimelineJson() => JsonNode.Parse(StudioJson.Serialize(TestData.Timeline()))!.AsObject();

    private static void Set(JsonObject root, string pointer, JsonNode? value)
    {
        var segments = pointer.Split('/', StringSplitOptions.RemoveEmptyEntries);
        JsonNode parent = root;
        foreach (var segment in segments[..^1])
        {
            parent = int.TryParse(segment, out var index) ? parent[index]! : parent[segment]!;
        }

        parent[segments[^1]] = value;
    }

    private static ValidationReport ParseInvalid<T>(JsonObject document, DocumentKind kind) where T : class
    {
        var report = new ValidationReport();

        var parsed = DocumentLoader.Parse<T>(document.ToJsonString(), kind, report.For("doc.json"));

        Assert.Null(parsed);
        Assert.True(report.HasErrors, "Expected schema errors.");
        Assert.All(report.Issues, i => Assert.Equal("SCHEMA", i.Code));
        return report;
    }

    private static void AssertSchemaErrorAt(ValidationReport report, string pointer) =>
        Assert.True(
            report.Issues.Any(i => i.Code == "SCHEMA" && i.Severity == Severity.Error && i.Path == pointer),
            $"Expected a SCHEMA error at {pointer} but got:" + Environment.NewLine + report.Describe());
}

public sealed class DocumentKindTests
{
    [Theory]
    [InlineData("brand.json", DocumentKind.Brand)]
    [InlineData("character.json", DocumentKind.Character)]
    [InlineData("STORY.JSON", DocumentKind.Story)]
    [InlineData("ep01.timeline.json", DocumentKind.Timeline)]
    public void DetectKindFromFileName_ConventionalName_ReturnsKind(string fileName, DocumentKind expected) =>
        Assert.Equal(expected, SchemaValidator.DetectKindFromFileName(Path.Combine("studio", fileName)));

    [Theory]
    [InlineData("prompts.json")]
    [InlineData("mystory.json")]
    [InlineData("story.json.bak")]
    [InlineData("timeline.schema.json")]
    public void DetectKindFromFileName_OtherName_ReturnsNull(string fileName) =>
        Assert.Null(SchemaValidator.DetectKindFromFileName(fileName));

    [Theory]
    [InlineData("../../schemas/story.schema.json", "brand.json", DocumentKind.Story)]
    [InlineData("https://filmaker.local/schemas/TIMELINE.schema.json", "notes.json", DocumentKind.Timeline)]
    [InlineData("https://example.com/other.schema.json", "character.json", DocumentKind.Character)]
    public void DetectKind_SchemaReference_WinsOverFileName(string schema, string fileName, DocumentKind expected)
    {
        using var document = JsonDocument.Parse(new JsonObject { ["$schema"] = schema }.ToJsonString());

        Assert.Equal(expected, SchemaValidator.DetectKind(fileName, document.RootElement));
    }

    [Fact]
    public void DetectKind_NoSchemaReferenceOrKnownName_ReturnsNull()
    {
        using var document = JsonDocument.Parse("[1, 2, 3]");

        Assert.Null(SchemaValidator.DetectKind("notes.json", document.RootElement));
    }

    [Fact]
    public void SchemaUri_AnyKind_EndsWithSchemaFileName()
    {
        foreach (var kind in Enum.GetValues<DocumentKind>())
        {
            Assert.EndsWith("/" + SchemaValidator.SchemaFileName(kind), SchemaValidator.SchemaUri(kind));
        }
    }
}
