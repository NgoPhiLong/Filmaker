using System.Text.Json;
using System.Text.Json.Nodes;
using Filmaker.Core.Json;
using Filmaker.Core.Json.Migrations;
using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Core.Validation;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

public sealed class DocumentMigratorTests
{
    /// <summary>Pretend story v0 called the title "name"; v1 renamed it.</summary>
    private sealed class RenameNameToTitle : IDocumentMigration
    {
        public DocumentKind Kind => DocumentKind.Story;

        public int From => 0;

        public void Apply(JsonObject document)
        {
            if (document["name"] is { } name)
            {
                document.Remove("name");
                document["title"] = name.GetValue<string>();
            }
        }
    }

    private static string LegacyStory()
    {
        var node = JsonNode.Parse(StudioJson.Serialize(TestData.CleanStory()))!.AsObject();
        var title = node["title"]!.GetValue<string>();
        node.Remove("title");
        node["name"] = title;
        node["schemaVersion"] = 0;
        return node.ToJsonString();
    }

    private static DocumentMigrator WithLegacyStep() => new(DocumentMigrator.CurrentVersions, [new RenameNameToTitle()]);

    [Fact]
    public void Parse_CurrentVersion_IsUnchangedAndNotFlagged()
    {
        var json = StudioJson.Serialize(TestData.CleanStory());
        var report = new ValidationReport();

        var story = DocumentLoader.Parse<Story>(json, DocumentKind.Story, report.For(null), WithLegacyStep(), out var migrated);

        Issues.AssertNoIssues(report);
        Assert.False(migrated);
        Assert.Equal(json, StudioJson.Serialize(story));
    }

    [Fact]
    public void Parse_OlderVersion_RunsChainedStepsBeforeSchemaValidation()
    {
        var report = new ValidationReport();

        var story = DocumentLoader.Parse<Story>(LegacyStory(), DocumentKind.Story, report.For(null), WithLegacyStep(), out var migrated);

        Assert.True(migrated);
        Assert.NotNull(story);
        Assert.Equal(1, story.SchemaVersion);
        Assert.Equal(TestData.CleanStory().Title, story.Title);
        Issues.AssertSingle(report, "SCHEMA_MIGRATED", Severity.Warning);
        Issues.AssertNoErrors(report);
    }

    [Fact]
    public void Parse_OlderVersionWithoutStep_ReportsMissingMigration()
    {
        var report = new ValidationReport();

        var story = DocumentLoader.Parse<Story>(LegacyStory(), DocumentKind.Story, report.For(null));

        Assert.Null(story);
        Issues.AssertSingle(report, "SCHEMA_MIGRATION_MISSING", Severity.Error);
        Issues.AssertLacks(report, "SCHEMA");
    }

    [Fact]
    public void Parse_NewerVersion_IsRefusedWithAClearError()
    {
        var node = JsonNode.Parse(StudioJson.Serialize(TestData.Timeline()))!.AsObject();
        node["schemaVersion"] = 99;
        var report = new ValidationReport();

        var timeline = DocumentLoader.Parse<Timeline>(node.ToJsonString(), DocumentKind.Timeline, report.For(null));

        Assert.Null(timeline);
        Issues.AssertSingle(report, "SCHEMA_VERSION_NEWER", Severity.Error);
        Issues.AssertLacks(report, "SCHEMA");
    }

    [Fact]
    public void Parse_MissingVersion_IsLeftToTheSchema()
    {
        var node = JsonNode.Parse(StudioJson.Serialize(TestData.Brand()))!.AsObject();
        node.Remove("schemaVersion");
        var report = new ValidationReport();

        Assert.Null(DocumentLoader.Parse<Brand>(node.ToJsonString(), DocumentKind.Brand, report.For(null)));
        Issues.AssertHas(report, "SCHEMA", Severity.Error);
    }

    [Fact]
    public void Constructor_RejectsDuplicateSteps() =>
        Assert.Throws<ArgumentException>(() => new DocumentMigrator(DocumentMigrator.CurrentVersions, [new RenameNameToTitle(), new RenameNameToTitle()]));

    [Fact]
    public void Default_CoversEveryDocumentKindAtVersionOne()
    {
        foreach (var kind in Enum.GetValues<DocumentKind>())
        {
            Assert.Equal(1, DocumentMigrator.Default.CurrentVersion(kind));
        }
    }

    [Fact]
    public void Migrate_DoesNotTouchTheInputDocument()
    {
        using var document = JsonDocument.Parse(LegacyStory());
        var before = document.RootElement.GetRawText();

        var result = WithLegacyStep().Migrate(DocumentKind.Story, document.RootElement, new ValidationReport().For(null), out var migrated);

        Assert.True(migrated);
        Assert.NotNull(result);
        Assert.Equal(before, document.RootElement.GetRawText());
        Assert.Equal(1, result.Value.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public void ScriptDocument_NewerStory_CannotBeOpened()
    {
        using var studio = new StudioFixture();
        var node = JsonNode.Parse(StudioJson.Serialize(TestData.CleanStory()))!.AsObject();
        node["schemaVersion"] = 2;
        var path = studio.Temp.WriteText("stories/demo/story.json", node.ToJsonString());

        var error = Assert.Throws<ScriptException>(() => ScriptDocument.Load(path));
        Assert.Contains("SCHEMA_VERSION_NEWER", error.Report!.ErrorCodes());
    }
}
