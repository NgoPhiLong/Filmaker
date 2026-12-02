using System.Text.Json.Serialization;

namespace LongAnimation.Core.Models;

public enum Beat { Hook, Setup, Development, Punchline, Cta }

public enum CameraShot
{
    ExtremeCloseUp,
    CloseUp,
    MediumCloseUp,
    MediumShot,
    MediumWide,
    WideShot,
    OverTheShoulder,
    TopDown,
    Pov,
}

public enum StagePosition { Left, Center, Right, Foreground, Background }

public sealed record Story
{
    public const string Narrator = "narrator";

    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }
    public required int SchemaVersion { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Language { get; init; }
    public required string Topic { get; init; }
    public required StoryBrief Brief { get; init; }
    public required StoryFormat Format { get; init; }
    public required IReadOnlyList<string> Cast { get; init; }
    public string? MusicId { get; init; }
    public string? Notes { get; init; }
    public required IReadOnlyList<StoryScene> Scenes { get; init; }
}

public sealed record StoryBrief
{
    public required string Concept { get; init; }
    public required string TargetAudience { get; init; }
    public required string Tone { get; init; }
    public required string Hook { get; init; }
    public string? EmotionalArc { get; init; }
    public required string CallToAction { get; init; }
}

public sealed record StoryFormat
{
    public required string AspectRatio { get; init; }
    public required double TargetDurationSec { get; init; }
}

public sealed record StoryScene
{
    public required string Id { get; init; }
    public required Beat Beat { get; init; }
    public required double EstimatedDurationSec { get; init; }
    public required string Location { get; init; }
    public string? BackgroundId { get; init; }
    public required CameraShot Camera { get; init; }
    public required string Action { get; init; }
    public string? Description { get; init; }
    public required IReadOnlyList<SceneCharacter> Characters { get; init; }
    public required IReadOnlyList<DialogueLine> Dialogue { get; init; }
    public string? OnScreenText { get; init; }
    public string? Motion { get; init; }
    public string? TransitionIn { get; init; }
    public IReadOnlyList<SceneSfx>? Sfx { get; init; }
    public string? Notes { get; init; }
}

public sealed record SceneCharacter
{
    public required string CharacterId { get; init; }
    public required string Expression { get; init; }
    public string? Pose { get; init; }
    public StagePosition? Position { get; init; }
}

public sealed record DialogueLine
{
    public required string Speaker { get; init; }
    public required string Text { get; init; }
    public string? Caption { get; init; }
    public string? Delivery { get; init; }
    public double? Speed { get; init; }
    public double? PauseBeforeSec { get; init; }
    public double? PauseAfterSec { get; init; }
}

public sealed record SceneSfx
{
    public required string Id { get; init; }
    public required double AtSec { get; init; }
    public double? GainDb { get; init; }
}
