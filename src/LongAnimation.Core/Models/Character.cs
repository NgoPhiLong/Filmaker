using System.Text.Json.Serialization;

namespace LongAnimation.Core.Models;

public enum CharacterStatus { Draft, Approved }

public enum VoiceGender { Male, Female, Neutral }

public enum ReferenceView { Front, ThreeQuarter, Side, Back, ExpressionSheet, PoseSheet, Other }

public sealed record Character
{
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }
    public required int SchemaVersion { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required CharacterStatus Status { get; init; }
    public required string Summary { get; init; }
    public required CharacterAppearance Appearance { get; init; }
    public required CharacterPersonality Personality { get; init; }
    public required CharacterVoice Voice { get; init; }
    public required IReadOnlyList<CharacterExpression> Expressions { get; init; }
    public required IReadOnlyList<CharacterPose> Poses { get; init; }
    public required CharacterImagePrompt ImagePrompt { get; init; }
    public required IReadOnlyList<ReferenceImage> ReferenceImages { get; init; }
    public required IReadOnlyList<string> ConsistencyRules { get; init; }

    public CharacterExpression? FindExpression(string id) => Expressions.FirstOrDefault(e => e.Id == id);

    public CharacterPose? FindPose(string id) => Poses.FirstOrDefault(p => p.Id == id);
}

public sealed record CharacterAppearance
{
    public required string Gender { get; init; }
    public required string AgeRange { get; init; }
    public required string BodyType { get; init; }
    public required string Proportions { get; init; }
    public required string Hair { get; init; }
    public required string Face { get; init; }
    public required string SkinTone { get; init; }
    public required CharacterOutfit Outfit { get; init; }
    public required IReadOnlyDictionary<string, string> Palette { get; init; }
    public required IReadOnlyList<string> DistinctiveFeatures { get; init; }
}

public sealed record CharacterOutfit
{
    public required string Top { get; init; }
    public required string Bottom { get; init; }
    public required string Shoes { get; init; }
    public IReadOnlyList<string>? Accessories { get; init; }
}

public sealed record CharacterPersonality
{
    public required IReadOnlyList<string> Traits { get; init; }
    public required string SpeechStyle { get; init; }
    public string? Humor { get; init; }
    public IReadOnlyList<string>? Catchphrases { get; init; }
    public IReadOnlyList<string>? Avoid { get; init; }
}

public sealed record CharacterVoice
{
    public required string Language { get; init; }
    public required VoiceGender Gender { get; init; }
    public string? Age { get; init; }
    public string? Accent { get; init; }
    public required string Description { get; init; }
    public required double DefaultSpeed { get; init; }
}

public sealed record CharacterExpression
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public string? Description { get; init; }
    public required string PromptHint { get; init; }
}

public sealed record CharacterPose
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string PromptHint { get; init; }
}

public sealed record CharacterImagePrompt
{
    public required string Identity { get; init; }
    public required string Style { get; init; }
    public required string Negative { get; init; }
}

public sealed record ReferenceImage
{
    public required string Path { get; init; }
    public required ReferenceView View { get; init; }
    public string? Description { get; init; }
}
