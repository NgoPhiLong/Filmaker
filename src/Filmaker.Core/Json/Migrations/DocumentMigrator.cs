using System.Text.Json;
using System.Text.Json.Nodes;
using Filmaker.Core.Validation;

namespace Filmaker.Core.Json.Migrations;

/// <summary>
/// Upgrades a document by exactly one schema version (<see cref="From"/> → <see cref="From"/> + 1).
/// Migrations only add or reshape data; they must never silently drop user content.
/// </summary>
public interface IDocumentMigration
{
    DocumentKind Kind { get; }

    int From { get; }

    /// <summary>Rewrites <paramref name="document"/> in place; <c>schemaVersion</c> is updated by the migrator.</summary>
    void Apply(JsonObject document);
}

/// <summary>
/// Brings older studio documents up to the current schema version before schema validation, and refuses
/// documents written by a newer filmaker instead of misreading them.
/// </summary>
public sealed class DocumentMigrator
{
    public const string VersionProperty = "schemaVersion";

    /// <summary>
    /// Schema versions this build reads and writes. Evolve schemas additively (new optional fields) whenever
    /// possible; bump a version only for breaking changes, together with a migration and its tests.
    /// </summary>
    public static IReadOnlyDictionary<DocumentKind, int> CurrentVersions { get; } = new Dictionary<DocumentKind, int>
    {
        [DocumentKind.Brand] = 1,
        [DocumentKind.Character] = 1,
        [DocumentKind.Story] = 1,
        [DocumentKind.Timeline] = 1,
    };

    private static readonly IReadOnlyList<IDocumentMigration> Registered = [];

    public static DocumentMigrator Default { get; } = new(CurrentVersions, Registered);

    private readonly IReadOnlyDictionary<DocumentKind, int> _current;
    private readonly Dictionary<(DocumentKind Kind, int From), IDocumentMigration> _steps = [];

    public DocumentMigrator(IReadOnlyDictionary<DocumentKind, int> currentVersions, IEnumerable<IDocumentMigration> migrations)
    {
        _current = currentVersions;
        foreach (var migration in migrations)
        {
            if (!_steps.TryAdd((migration.Kind, migration.From), migration))
            {
                throw new ArgumentException($"Trùng migration {migration.Kind} v{migration.From}.", nameof(migrations));
            }
        }
    }

    public int CurrentVersion(DocumentKind kind) => _current[kind];

    /// <summary>
    /// Returns the document to validate: <paramref name="root"/> itself when nothing changes (also when
    /// <c>schemaVersion</c> is missing or not an integer, which the schema then reports), a migrated copy for
    /// older versions, or <c>null</c> after reporting an error.
    /// </summary>
    /// <param name="migrated"><c>true</c> when the returned document differs from the input.</param>
    public JsonElement? Migrate(DocumentKind kind, JsonElement root, IssueSink sink, out bool migrated)
    {
        migrated = false;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(VersionProperty, out var property)
            || property.ValueKind != JsonValueKind.Number
            || !property.TryGetInt32(out var version))
        {
            return root;
        }

        var current = CurrentVersion(kind);
        if (version == current)
        {
            return root;
        }

        if (version > current)
        {
            sink.Error("SCHEMA_VERSION_NEWER", "/" + VersionProperty,
                $"File dùng schemaVersion {version} nhưng bản filmaker này chỉ đọc được tới {current}. Hãy cập nhật filmaker.");
            return null;
        }

        var document = JsonNode.Parse(root.GetRawText())!.AsObject();
        for (var step = version; step < current; step++)
        {
            if (!_steps.TryGetValue((kind, step), out var migration))
            {
                sink.Error("SCHEMA_MIGRATION_MISSING", "/" + VersionProperty,
                    $"Không có bước nâng cấp {kind.ToString().ToLowerInvariant()} từ schemaVersion {step} lên {step + 1}.");
                return null;
            }

            migration.Apply(document);
            document[VersionProperty] = step + 1;
        }

        migrated = true;
        return JsonSerializer.SerializeToElement(document);
    }
}
