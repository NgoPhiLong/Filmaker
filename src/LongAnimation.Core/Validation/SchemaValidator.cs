using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Json.Schema;

namespace LongAnimation.Core.Validation;

public enum DocumentKind { Character, Brand, Story, Timeline }

/// <summary>Validates documents against the JSON Schemas embedded from <c>studio/schemas</c>.</summary>
public static class SchemaValidator
{
    private static readonly ConcurrentDictionary<DocumentKind, Lazy<JsonSchema>> Schemas = new();

    public static string SchemaFileName(DocumentKind kind) => kind switch
    {
        DocumentKind.Character => "character.schema.json",
        DocumentKind.Brand => "brand.schema.json",
        DocumentKind.Story => "story.schema.json",
        DocumentKind.Timeline => "timeline.schema.json",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string SchemaUri(DocumentKind kind) => $"https://long-animation.local/schemas/{SchemaFileName(kind)}";

    /// <summary>Guesses the document kind from its <c>$schema</c> value, then from the file name.</summary>
    public static DocumentKind? DetectKind(string filePath, JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("$schema", out var schemaProperty)
            && schemaProperty.ValueKind == JsonValueKind.String)
        {
            var schema = schemaProperty.GetString() ?? "";
            foreach (var kind in Enum.GetValues<DocumentKind>())
            {
                if (schema.EndsWith(SchemaFileName(kind), StringComparison.OrdinalIgnoreCase))
                {
                    return kind;
                }
            }
        }

        return DetectKindFromFileName(filePath);
    }

    public static DocumentKind? DetectKindFromFileName(string filePath)
    {
        var name = Path.GetFileName(filePath).ToLowerInvariant();
        foreach (var kind in Enum.GetValues<DocumentKind>())
        {
            var expected = kind.ToString().ToLowerInvariant() + ".json";
            if (name == expected || name.EndsWith("." + expected, StringComparison.Ordinal))
            {
                return kind;
            }
        }

        return null;
    }

    /// <returns><c>true</c> when the document satisfies the schema.</returns>
    public static bool Validate(DocumentKind kind, JsonElement root, IssueSink sink)
    {
        var schema = Schemas.GetOrAdd(kind, k => new Lazy<JsonSchema>(() => Load(k))).Value;
        var results = schema.Evaluate(root, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (results.IsValid)
        {
            return true;
        }

        var reported = new HashSet<(string, string)>();
        foreach (var node in Flatten(results))
        {
            if (node.Errors is null)
            {
                continue;
            }

            var location = node.InstanceLocation.ToString();
            foreach (var (keyword, message) in node.Errors)
            {
                var text = Describe(keyword, message, location);
                if (reported.Add((location, text)))
                {
                    sink.Error("SCHEMA", location, text);
                }
            }
        }

        if (reported.Count == 0)
        {
            sink.Error("SCHEMA", "", "Tài liệu không khớp schema " + SchemaFileName(kind) + ".");
        }

        return false;
    }

    private static IEnumerable<EvaluationResults> Flatten(EvaluationResults root)
    {
        var stack = new Stack<EvaluationResults>();
        stack.Push(root);
        var ordered = new List<EvaluationResults>();
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            ordered.Add(node);
            if (node.Details is { } details)
            {
                for (var i = details.Count - 1; i >= 0; i--)
                {
                    stack.Push(details[i]);
                }
            }
        }

        return ordered;
    }

    private static string Describe(string keyword, string message, string location)
    {
        if (message.Contains("false schema", StringComparison.OrdinalIgnoreCase))
        {
            var name = location.Length == 0 ? "?" : location[(location.LastIndexOf('/') + 1)..];
            return $"Thuộc tính '{name}' không được phép (kiểm tra chính tả tên trường). [{keyword}]";
        }

        return $"{message} [{keyword}]";
    }

    private static JsonSchema Load(DocumentKind kind)
    {
        var resourceName = "LongAnimation.Schemas." + SchemaFileName(kind);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded schema '{resourceName}' not found.");
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        var options = new BuildOptions { SchemaRegistry = new SchemaRegistry() };
        return JsonSchema.FromText(text, options, new Uri(SchemaUri(kind)));
    }
}
