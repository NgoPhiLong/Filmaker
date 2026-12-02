using System.Text.Json;
using System.Text.Json.Serialization;

namespace LongAnimation.Core.PowerPoint;

public enum PowerPointLayerRole { Character, Text, Prop, Other }

public sealed record PowerPointLine
{
    public required string Text { get; init; }
    public string? AudioPath { get; init; }
}

public sealed record PowerPointSlideSettings
{
    public int Version { get; init; } = 1;
    public int MinimumDurationMs { get; init; } = 4000;
    public bool Captions { get; init; }
    public IReadOnlyList<PowerPointLine> Lines { get; init; } = [];
}

public sealed record PowerPointShapeSettings
{
    public int Version { get; init; } = 1;
    public PowerPointLayerRole Role { get; init; }
    public int? StartMs { get; init; }
    public int? StartLine { get; init; }
    public int? EndMs { get; init; }
    public int? EndLine { get; init; }
}

public static class PowerPointMetadata
{
    public const string SlideTag = "LONGANIM_SLIDE_V1";
    public const string ShapeTag = "LONGANIM_SHAPE_V1";
    public const int MaxTagLength = 16_000;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<PowerPointLayerRole>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static PowerPointSlideSettings ReadSlide(string? value)
    {
        if (string.IsNullOrEmpty(value)) return new PowerPointSlideSettings();
        var settings = Read<PowerPointSlideSettings>(value, "slide");
        Validate(settings);
        return settings;
    }

    public static PowerPointShapeSettings? ReadShape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var settings = Read<PowerPointShapeSettings>(value, "hình");
        Validate(settings);
        return settings;
    }

    public static string WriteSlide(PowerPointSlideSettings settings)
    {
        Validate(settings);
        return Write(settings);
    }

    public static string WriteShape(PowerPointShapeSettings settings)
    {
        Validate(settings);
        return Write(settings);
    }

    public static void Validate(PowerPointSlideSettings settings)
    {
        if (settings.Version != 1) throw new InvalidOperationException("Phiên bản cấu hình slide không được hỗ trợ.");
        if (settings.MinimumDurationMs is < 1000 or > 600_000)
            throw new InvalidOperationException("Thời lượng tối thiểu của slide phải từ 1 đến 600 giây.");
        if (settings.Lines is null || settings.Lines.Count > 60)
            throw new InvalidOperationException("Một slide được phép có tối đa 60 câu thoại.");
        for (var i = 0; i < settings.Lines.Count; i++)
        {
            var line = settings.Lines[i];
            if (line is null || string.IsNullOrWhiteSpace(line.Text) || line.Text.Length > 2000)
                throw new InvalidOperationException($"Câu {i + 1} phải có nội dung và không quá 2000 ký tự.");
            if (line.AudioPath is { Length: > 2048 })
                throw new InvalidOperationException($"Đường dẫn file giọng của câu {i + 1} quá dài.");
        }
    }

    public static void Validate(PowerPointShapeSettings settings)
    {
        if (settings.Version != 1) throw new InvalidOperationException("Phiên bản cấu hình hình không được hỗ trợ.");
        if (!Enum.IsDefined(settings.Role)) throw new InvalidOperationException("Vai trò của hình không hợp lệ.");
        ValidateAnchor(settings.StartMs, settings.StartLine, "bắt đầu");
        ValidateAnchor(settings.EndMs, settings.EndLine, "kết thúc");
    }

    private static void ValidateAnchor(int? ms, int? line, string name)
    {
        if (ms.HasValue && line.HasValue)
            throw new InvalidOperationException($"Mốc {name} chỉ được chọn mili giây hoặc số câu, không phải cả hai.");
        if (ms is < 0 or > 600_000 || line is < 1 or > 60)
            throw new InvalidOperationException($"Mốc {name} không hợp lệ.");
    }

    private static T Read<T>(string value, string subject)
    {
        if (value.Length > MaxTagLength) throw new InvalidOperationException($"Cấu hình {subject} quá dài.");
        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1)
            {
                throw new InvalidOperationException($"Phiên bản cấu hình {subject} không được hỗ trợ.");
            }

            return JsonSerializer.Deserialize<T>(value, Options)
                ?? throw new InvalidOperationException($"Cấu hình {subject} rỗng.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Cấu hình {subject} không hợp lệ: {ex.Message}", ex);
        }
    }

    private static string Write<T>(T value)
    {
        var result = JsonSerializer.Serialize(value, Options);
        if (result.Length > MaxTagLength) throw new InvalidOperationException("Cấu hình quá dài để lưu trong PowerPoint.");
        return result;
    }
}
