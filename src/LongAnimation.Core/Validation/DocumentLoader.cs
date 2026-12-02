using System.Text.Json;
using LongAnimation.Core.Json;

namespace LongAnimation.Core.Validation;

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

    public static T? Parse<T>(string json, DocumentKind kind, IssueSink sink) where T : class
    {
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
            if (!SchemaValidator.Validate(kind, document.RootElement, sink))
            {
                return null;
            }

            try
            {
                return document.RootElement.Deserialize<T>(StudioJson.Options);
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
