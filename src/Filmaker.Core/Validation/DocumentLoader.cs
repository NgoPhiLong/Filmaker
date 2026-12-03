using System.Text.Json;
using Filmaker.Core.Json;
using Filmaker.Core.Json.Migrations;

namespace Filmaker.Core.Validation;

/// <summary>Reads a studio document: parse → JSON Schema → typed model. Every failure becomes an issue.</summary>
public static class DocumentLoader
{
    public static T? Load<T>(string path, DocumentKind kind, IssueSink sink) where T : class
    {
        if (!File.Exists(path))
        {
            sink.Error("FILE_MISSING", "", $"Không tìm thấy file: {path}");
            return null;
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            sink.Error("FILE_MISSING", "", $"Không đọc được file: {ex.Message}");
            return null;
        }

        return Parse<T>(text, kind, sink);
    }

    public static T? Parse<T>(string json, DocumentKind kind, IssueSink sink) where T : class =>
        Parse<T>(json, kind, sink, DocumentMigrator.Default, out _);

    /// <param name="migrated"><c>true</c> when an older schema version was upgraded in memory (the file is unchanged).</param>
    public static T? Parse<T>(string json, DocumentKind kind, IssueSink sink, DocumentMigrator migrator, out bool migrated) where T : class
    {
        migrated = false;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException ex)
        {
            sink.Error("JSON_PARSE", "", $"JSON không hợp lệ (dòng {ex.LineNumber + 1}, cột {ex.BytePositionInLine + 1}): {FirstLine(ex.Message)}");
            return null;
        }

        using (document)
        {
            if (migrator.Migrate(kind, document.RootElement, sink, out migrated) is not { } root)
            {
                return null;
            }

            if (migrated)
            {
                sink.Warning("SCHEMA_MIGRATED", "/" + DocumentMigrator.VersionProperty,
                    $"File dùng schemaVersion cũ và đã được nâng lên {migrator.CurrentVersion(kind)} khi đọc; lưu lại để cập nhật file.");
            }

            if (!SchemaValidator.Validate(kind, root, sink))
            {
                return null;
            }

            try
            {
                return root.Deserialize<T>(StudioJson.Options);
            }
            catch (JsonException ex)
            {
                sink.Error("JSON_PARSE", ex.Path ?? "", $"Không đọc được dữ liệu: {FirstLine(ex.Message)}");
                return null;
            }
        }
    }

    private static string FirstLine(string message)
    {
        var index = message.IndexOfAny(['\r', '\n']);
        return index < 0 ? message : message[..index];
    }
}
