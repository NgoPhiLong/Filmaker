using System.Text.Json.Serialization;

namespace Filmaker.Core.Models;

public enum CaptionPosition { Bottom, Center, Top }

/// <summary>What fills the empty bands around a contained (letterboxed) picture.</summary>
public enum ContainFill { Blur, Color }

public enum Easing { Linear, EaseIn, EaseOut, EaseInOut }

public enum TransitionType
{
    Cut,
    Fade,
    Dissolve,
    FadeBlack,
    FadeWhite,
    SlideLeft,
    SlideRight,
    SlideUp,
    SlideDown,
    WipeLeft,
    WipeRight,
    SmoothLeft,
    SmoothRight,
    ZoomIn,
    CircleOpen,
}

public sealed record Brand
{
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }
    public required int SchemaVersion { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required BrandVideo Video { get; init; }
    public required IReadOnlyDictionary<string, string> Palette { get; init; }
    public required IReadOnlyList<BrandFont> Fonts { get; init; }
    public required IReadOnlyDictionary<string, BrandCaptionStyle> CaptionStyles { get; init; }
    public required IReadOnlyDictionary<string, MotionPreset> MotionPresets { get; init; }
    public required IReadOnlyDictionary<string, TransitionPreset> Transitions { get; init; }
    public required BrandAudio Audio { get; init; }
    public required BrandVisualStyle VisualStyle { get; init; }
    public required BrandContent Content { get; init; }
    public required BrandTiming Timing { get; init; }
    public required BrandDefaults Defaults { get; init; }

    public BrandFont? FindFont(string id) => Fonts.FirstOrDefault(f => f.Id == id);
}

public sealed record BrandVideo
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Fps { get; init; }
    public required double MinDurationSec { get; init; }
    public required double MaxDurationSec { get; init; }
    public required string Background { get; init; }
    public required SafeArea SafeArea { get; init; }

    /// <summary>Defaults to <see cref="ContainFill.Blur"/>; <see cref="ContainFill.Color"/> pads with <see cref="Background"/>.</summary>
    public ContainFill? ContainFill { get; init; }
}

public sealed record SafeArea
{
    public required int Top { get; init; }
    public required int Bottom { get; init; }
    public required int Left { get; init; }
    public required int Right { get; init; }
}

public sealed record BrandFont
{
    public required string Id { get; init; }
    public required string Family { get; init; }
    public required string File { get; init; }
    public string? License { get; init; }
}

public sealed record BrandCaptionStyle
{
    public required string FontId { get; init; }
    public required int SizePx { get; init; }
    public required string Color { get; init; }
    public required string OutlineColor { get; init; }
    public required double OutlinePx { get; init; }
    public double? ShadowPx { get; init; }
    public string? ShadowColor { get; init; }
    public string? BackgroundColor { get; init; }
    /// <summary>When set, words light up in this colour as they are spoken (karaoke), if word timings exist.</summary>
    public string? HighlightColor { get; init; }
    public required CaptionPosition Position { get; init; }
    public required int MarginV { get; init; }
    public int? MarginL { get; init; }
    public int? MarginR { get; init; }
    public required int MaxCharsPerLine { get; init; }
    public required int MaxLines { get; init; }
    public bool? Uppercase { get; init; }
}

public sealed record MotionFrame
{
    public required double Scale { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
}

public sealed record MotionShake
{
    public required double Amplitude { get; init; }
    public required double FrequencyHz { get; init; }
    public bool? Decay { get; init; }
}

/// <summary>Ken Burns style camera move over a still image (shared by brand presets and timelines).</summary>
public sealed record MotionPreset
{
    public required MotionFrame From { get; init; }
    public required MotionFrame To { get; init; }
    public required Easing Easing { get; init; }
    public MotionShake? Shake { get; init; }
}

public sealed record TransitionPreset
{
    public required TransitionType Type { get; init; }
    public required int DurationMs { get; init; }
}

public sealed record BrandAudio
{
    public required double TargetLufs { get; init; }
    public required double TruePeakDb { get; init; }
    public required double VoiceGainDb { get; init; }
    public required double MusicGainDb { get; init; }
    public required double SfxGainDb { get; init; }
    public required int MusicFadeInMs { get; init; }
    public required int MusicFadeOutMs { get; init; }
    public required bool DuckMusicUnderVoice { get; init; }
    public required NarratorVoice NarratorVoice { get; init; }
    public required IReadOnlyList<LibraryItem> SfxLibrary { get; init; }
    public required IReadOnlyList<LibraryItem> MusicLibrary { get; init; }
}

public sealed record NarratorVoice
{
    public required string Language { get; init; }
    public required VoiceGender Gender { get; init; }
    public string? Age { get; init; }
    public string? Accent { get; init; }
    public required string Description { get; init; }
    public double? DefaultSpeed { get; init; }
}

public sealed record LibraryItem
{
    public required string Id { get; init; }
    public required string Description { get; init; }
    public string? File { get; init; }
    public string? License { get; init; }
}

public sealed record BrandVisualStyle
{
    public required string Summary { get; init; }
    public required string Prompt { get; init; }
    public required string Negative { get; init; }
}

public sealed record BrandContent
{
    public required string Language { get; init; }
    public required string Audience { get; init; }
    public required string Tone { get; init; }
    public required IReadOnlyList<string> Rules { get; init; }
}

public sealed record BrandTiming
{
    public required int LeadInMs { get; init; }
    public required int TailMs { get; init; }
    public required int LineGapMs { get; init; }
    public required int MinSceneMs { get; init; }
    public required int MaxSceneMs { get; init; }
    public required int MaxHookMs { get; init; }
    public required double SyllablesPerSecond { get; init; }
    /// <summary>Length of layer entrance/exit presets; <c>null</c> = 350 ms, 0 disables them.</summary>
    public int? LayerAnimationMs { get; init; }
}

public sealed record BrandDefaults
{
    public required string CaptionStyle { get; init; }
    public required string OnScreenTextStyle { get; init; }
    public required string Transition { get; init; }
    public required IReadOnlyList<string> MotionCycle { get; init; }
}
