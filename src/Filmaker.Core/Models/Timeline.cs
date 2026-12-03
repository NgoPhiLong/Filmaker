using System.Text.Json.Serialization;

namespace Filmaker.Core.Models;

public enum AssetType { Image, Video, Audio, Font }

public enum AssetSourceKind { Manual, Generated, Placeholder, Library, Recorded, Tts }

/// <summary>How a picture is fitted to the canvas. <see cref="ContainBlur"/> letterboxes over a blurred, cover-cropped copy of itself.</summary>
public enum VisualFit { Cover, Contain, ContainBlur }

/// <summary>Render-ready edit decision list. All times are integer milliseconds.</summary>
public sealed record Timeline
{
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }
    public required int SchemaVersion { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? StoryId { get; init; }
    public string? Generator { get; init; }
    public required TimelineCanvas Canvas { get; init; }
    public required int DurationMs { get; init; }
    public required IReadOnlyList<TimelineAsset> Assets { get; init; }
    public required IReadOnlyDictionary<string, TimelineCaptionStyle> CaptionStyles { get; init; }
    public required IReadOnlyList<TimelineScene> Scenes { get; init; }
    public required IReadOnlyList<MusicCue> Music { get; init; }
    public required TimelineAudio Audio { get; init; }

    public TimelineAsset? FindAsset(string id) => Assets.FirstOrDefault(a => a.Id == id);
}

public sealed record TimelineCanvas
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Fps { get; init; }
    public required string Background { get; init; }
}

public sealed record TimelineAsset
{
    public required string Id { get; init; }
    public required AssetType Type { get; init; }
    public required string Path { get; init; }
    public int? DurationMs { get; init; }
    public AssetSource? Source { get; init; }
}

public sealed record AssetSource
{
    public required AssetSourceKind Kind { get; init; }
    public string? Provider { get; init; }
    public string? Model { get; init; }
    public string? Prompt { get; init; }
    public string? License { get; init; }
    public string? Notes { get; init; }
}

public sealed record TimelineCaptionStyle
{
    public required string FontFamily { get; init; }
    public string? FontAssetId { get; init; }
    public required int SizePx { get; init; }
    public required string Color { get; init; }
    public required string OutlineColor { get; init; }
    public required double OutlinePx { get; init; }
    public required double ShadowPx { get; init; }
    public string? ShadowColor { get; init; }
    public string? BackgroundColor { get; init; }
    public string? HighlightColor { get; init; }
    public required CaptionPosition Position { get; init; }
    public required int MarginV { get; init; }
    public required int MarginL { get; init; }
    public required int MarginR { get; init; }
    public required bool Uppercase { get; init; }
}

public sealed record TimelineScene
{
    public required string Id { get; init; }
    public required int StartMs { get; init; }
    public required int DurationMs { get; init; }
    public TimelineTransition? TransitionIn { get; init; }
    public required TimelineVisual Visual { get; init; }
    public required IReadOnlyList<AudioClip> Voice { get; init; }
    public required IReadOnlyList<AudioClip> Sfx { get; init; }
    public required IReadOnlyList<Caption> Captions { get; init; }
    public IReadOnlyList<TimelineOverlay>? Overlays { get; init; }

    [JsonIgnore]
    public int EndMs => StartMs + DurationMs;
}

public sealed record TimelineOverlay
{
    public required string AssetId { get; init; }
    public required int StartMs { get; init; }
    public required int EndMs { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public bool? WhiteBackplate { get; init; }
    public LayerAnimation? Animation { get; init; }
}

/// <summary>
/// Keyframed movement of a layer. Each track holds its first value before its first keyframe and its last value
/// after its last one. Opacity is limited to what both renderers fade: 0/1 values, linear, in then out.
/// </summary>
public sealed record LayerAnimation
{
    /// <summary>Horizontal offset as a fraction of the canvas width.</summary>
    public IReadOnlyList<Keyframe>? X { get; init; }
    /// <summary>Vertical offset as a fraction of the canvas height.</summary>
    public IReadOnlyList<Keyframe>? Y { get; init; }
    /// <summary>Size multiplier around the centre of the layer.</summary>
    public IReadOnlyList<Keyframe>? Scale { get; init; }
    public IReadOnlyList<Keyframe>? Opacity { get; init; }
}

public sealed record Keyframe
{
    /// <summary>Milliseconds from the start of the layer.</summary>
    public required int AtMs { get; init; }
    public required double Value { get; init; }
    /// <summary>Curve of the segment that ends at this keyframe; <c>null</c> = linear.</summary>
    public Easing? Easing { get; init; }
}

public sealed record TimelineTransition
{
    public required TransitionType Type { get; init; }
    public required int DurationMs { get; init; }
}

public sealed record TimelineVisual
{
    public required string AssetId { get; init; }
    public required VisualFit Fit { get; init; }
    public MotionPreset? Motion { get; init; }
}

/// <summary>Audio placed relative to the start of its scene.</summary>
public sealed record AudioClip
{
    public required string AssetId { get; init; }
    public required int StartMs { get; init; }
    public double? GainDb { get; init; }
}

/// <summary>Caption timed relative to the start of its scene.</summary>
public sealed record Caption
{
    public required string Text { get; init; }
    public required int StartMs { get; init; }
    public required int EndMs { get; init; }
    public required string StyleId { get; init; }
    public CaptionPlacement? Placement { get; init; }
    /// <summary>
    /// One entry per space- or line-separated token of <see cref="Text"/>, timed relative to the scene.
    /// Only present when the style highlights spoken words (karaoke).
    /// </summary>
    public IReadOnlyList<CaptionWord>? Words { get; init; }
    /// <summary>Only for captions with a <see cref="Placement"/>.</summary>
    public LayerAnimation? Animation { get; init; }
}

public sealed record CaptionWord
{
    public required string Text { get; init; }
    public required int StartMs { get; init; }
    public required int EndMs { get; init; }
}

public sealed record CaptionPlacement
{
    public required double X { get; init; }
    public required double Y { get; init; }
}

/// <summary>Music bed placed on the absolute timeline.</summary>
public sealed record MusicCue
{
    public required string AssetId { get; init; }
    public required int StartMs { get; init; }
    public required int EndMs { get; init; }
    public required double GainDb { get; init; }
    public required int FadeInMs { get; init; }
    public required int FadeOutMs { get; init; }
    public required bool Loop { get; init; }
}

public sealed record TimelineAudio
{
    public required double TargetLufs { get; init; }
    public required double TruePeakDb { get; init; }
    public required bool DuckMusicUnderVoice { get; init; }
    public bool? Normalize { get; init; }
}
