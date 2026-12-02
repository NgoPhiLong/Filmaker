using LongAnimation.Core.Models;

namespace LongAnimation.Tests.TestSupport;

/// <summary>Small hand-built model objects that satisfy the schemas and the semantic rules.</summary>
public static class TestData
{
    public const string CharacterId = "long";

    public static MotionPreset Motion(double fromScale, double fromX, double fromY, double toScale, double toX, double toY, Easing easing = Easing.EaseInOut) => new()
    {
        From = new MotionFrame { Scale = fromScale, X = fromX, Y = fromY },
        To = new MotionFrame { Scale = toScale, X = toX, Y = toY },
        Easing = easing,
    };

    public static BrandCaptionStyle MainCaptionStyle() => new()
    {
        FontId = "caption",
        SizePx = 72,
        Color = "#FFFFFF",
        OutlineColor = "#1E1E1E",
        OutlinePx = 6,
        ShadowPx = 2,
        ShadowColor = "#00000080",
        Position = CaptionPosition.Bottom,
        MarginV = 560,
        MaxCharsPerLine = 22,
        MaxLines = 2,
    };

    public static BrandCaptionStyle TitleCaptionStyle() => new()
    {
        FontId = "title",
        SizePx = 84,
        Color = "#FFD23F",
        OutlineColor = "#1E1E1E",
        OutlinePx = 8,
        Position = CaptionPosition.Top,
        MarginV = 300,
        MaxCharsPerLine = 18,
        MaxLines = 2,
        Uppercase = true,
    };

    public static Brand Brand() => new()
    {
        SchemaVersion = 1,
        Id = "test-brand",
        Name = "Test Brand",
        Video = new BrandVideo
        {
            Width = 1080,
            Height = 1920,
            Fps = 30,
            MinDurationSec = 30,
            MaxDurationSec = 90,
            Background = "#FFF8E7",
            SafeArea = new SafeArea { Top = 160, Bottom = 480, Left = 64, Right = 160 },
        },
        Palette = new Dictionary<string, string> { ["ink"] = "#1E1E1E", ["cream"] = "#FFF8E7" },
        Fonts =
        [
            new BrandFont { Id = "caption", Family = "Be Vietnam Pro ExtraBold", File = "fonts/caption.ttf" },
            new BrandFont { Id = "title", Family = "Be Vietnam Pro Black", File = "fonts/title.ttf" },
            new BrandFont { Id = "body", Family = "Be Vietnam Pro SemiBold", File = "fonts/body.ttf" },
        ],
        CaptionStyles = new Dictionary<string, BrandCaptionStyle>
        {
            ["main"] = MainCaptionStyle(),
            ["title"] = TitleCaptionStyle(),
        },
        MotionPresets = new Dictionary<string, MotionPreset>
        {
            ["static"] = Motion(1, 0.5, 0.5, 1, 0.5, 0.5, Easing.Linear),
            ["slow_zoom_in"] = Motion(1, 0.5, 0.5, 1.12, 0.5, 0.5),
            ["pan_right"] = Motion(1.15, 0.44, 0.5, 1.15, 0.56, 0.5),
        },
        Transitions = new Dictionary<string, TransitionPreset>
        {
            ["cut"] = new TransitionPreset { Type = TransitionType.Cut, DurationMs = 0 },
            ["quick_fade"] = new TransitionPreset { Type = TransitionType.Fade, DurationMs = 200 },
        },
        Audio = new BrandAudio
        {
            TargetLufs = -14,
            TruePeakDb = -1.5,
            VoiceGainDb = 0,
            MusicGainDb = -20,
            SfxGainDb = -6,
            MusicFadeInMs = 500,
            MusicFadeOutMs = 1200,
            DuckMusicUnderVoice = true,
            NarratorVoice = new NarratorVoice { Language = "vi-VN", Gender = VoiceGender.Male, Description = "Giọng kể chuyện ấm, hơi tếu" },
            SfxLibrary =
            [
                new LibraryItem { Id = "pop", Description = "Tiếng pop", File = "audio/sfx/pop.wav" },
                new LibraryItem { Id = "record_scratch", Description = "Tiếng đĩa xước" },
            ],
            MusicLibrary =
            [
                new LibraryItem { Id = "light_comedy", Description = "Nhạc hài nhẹ" },
            ],
        },
        VisualStyle = new BrandVisualStyle
        {
            Summary = "Hoạt hình 2D phẳng",
            Prompt = "Flat 2D cartoon illustration, bold clean outlines, warm pastel colors.",
            Negative = "photorealistic, 3d render, text, watermark",
        },
        Content = new BrandContent
        {
            Language = "vi-VN",
            Audience = "Dân văn phòng trẻ",
            Tone = "Hài hước, tự giễu",
            Rules = ["Không chửi thề"],
        },
        Timing = new BrandTiming
        {
            LeadInMs = 150,
            TailMs = 350,
            LineGapMs = 200,
            MinSceneMs = 1200,
            MaxSceneMs = 8000,
            MaxHookMs = 3000,
            SyllablesPerSecond = 4.2,
        },
        Defaults = new BrandDefaults
        {
            CaptionStyle = "main",
            OnScreenTextStyle = "title",
            Transition = "quick_fade",
            MotionCycle = ["slow_zoom_in", "pan_right"],
        },
    };

    public static Character Character(string id = CharacterId) => new()
    {
        SchemaVersion = 1,
        Id = id,
        Name = "Long",
        Status = CharacterStatus.Approved,
        Summary = "Nhân viên văn phòng trẻ, lương về là tiêu hết.",
        Appearance = new CharacterAppearance
        {
            Gender = "nam",
            AgeRange = "25-28",
            BodyType = "gầy, cao vừa",
            Proportions = "chibi 1:3",
            Hair = "tóc đen rối",
            Face = "mắt to, lông mày rậm",
            SkinTone = "ngăm nhẹ",
            Outfit = new CharacterOutfit { Top = "hoodie xanh navy", Bottom = "quần jean", Shoes = "giày thể thao trắng" },
            Palette = new Dictionary<string, string> { ["hoodie"] = "#2F3E5C" },
            DistinctiveFeatures = ["nốt ruồi dưới mắt trái"],
        },
        Personality = new CharacterPersonality { Traits = ["lạc quan"], SpeechStyle = "nói nhanh, hay than" },
        Voice = new CharacterVoice { Language = "vi-VN", Gender = VoiceGender.Male, Description = "Giọng nam trẻ, miền Nam", DefaultSpeed = 1.0 },
        Expressions =
        [
            new CharacterExpression { Id = "happy", Label = "Vui", PromptHint = "big happy grin" },
            new CharacterExpression { Id = "shocked", Label = "Sốc", PromptHint = "wide eyes, jaw dropped" },
        ],
        Poses =
        [
            new CharacterPose { Id = "standing", Label = "Đứng", PromptHint = "standing upright" },
            new CharacterPose { Id = "holding_cup", Label = "Cầm ly", PromptHint = "holding a bubble tea cup" },
        ],
        ImagePrompt = new CharacterImagePrompt
        {
            Identity = "Long, a young Vietnamese office worker with messy black hair and a navy hoodie",
            Style = "flat 2D cartoon, thick outlines",
            Negative = "realistic, extra fingers, Text",
        },
        ReferenceImages = [new ReferenceImage { Path = "refs/front.png", View = ReferenceView.Front }],
        ConsistencyRules = ["Luôn mặc hoodie xanh navy"],
    };

    public static SceneCharacter OnScreen(string expression = "happy", string? pose = null, StagePosition? position = null) => new()
    {
        CharacterId = CharacterId,
        Expression = expression,
        Pose = pose,
        Position = position,
    };

    public static DialogueLine Line(string text, string speaker = CharacterId) => new() { Speaker = speaker, Text = text };

    public static StoryScene Scene(string id, Beat beat, double estimatedSec, params DialogueLine[] dialogue) => new()
    {
        Id = id,
        Beat = beat,
        EstimatedDurationSec = estimatedSec,
        Location = "phòng trọ nhỏ",
        Camera = CameraShot.MediumShot,
        Action = "Long nhìn điện thoại",
        Characters = [OnScreen()],
        Dialogue = dialogue,
    };

    public static Story Story(params StoryScene[] scenes) => new()
    {
        SchemaVersion = 1,
        Id = "test-story",
        Title = "Lương đi đâu?",
        Language = "vi-VN",
        Topic = "tiền lương",
        Brief = new StoryBrief
        {
            Concept = "Lương vừa về đã hết",
            TargetAudience = "Dân văn phòng",
            Tone = "Hài",
            Hook = "Lương mới về hôm qua",
            CallToAction = "Theo dõi để xem tiếp",
        },
        Format = new StoryFormat { AspectRatio = "9:16", TargetDurationSec = 30 },
        Cast = [CharacterId],
        Scenes = scenes,
    };

    /// <summary>Five scenes (hook … cta), ≈ 30 s in total, which pass <c>StoryRules</c> without any issue.</summary>
    public static Story CleanStory() => Story(
        Scene("s01", Beat.Hook, 2.5, Line("Ủa... lương mới về hôm qua mà?")),
        Scene("s02", Beat.Setup, 7),
        Scene("s03", Beat.Development, 7),
        Scene("s04", Beat.Punchline, 7),
        Scene("s05", Beat.Cta, 6.5));

    public static TimelineCaptionStyle TimelineStyle(CaptionPosition position = CaptionPosition.Bottom) => new()
    {
        FontFamily = "Be Vietnam Pro ExtraBold",
        FontAssetId = "font_caption",
        SizePx = 72,
        Color = "#FFFFFF",
        OutlineColor = "#1E1E1E",
        OutlinePx = 6,
        ShadowPx = 2,
        ShadowColor = "#00000080",
        Position = position,
        MarginV = 560,
        MarginL = 64,
        MarginR = 160,
        Uppercase = false,
    };

    public static TimelineScene TimelineScene(string id, int startMs, int durationMs, string visualAssetId, TimelineTransition? transitionIn = null) => new()
    {
        Id = id,
        StartMs = startMs,
        DurationMs = durationMs,
        TransitionIn = transitionIn,
        Visual = new TimelineVisual { AssetId = visualAssetId, Fit = VisualFit.Cover },
        Voice = [],
        Sfx = [],
        Captions = [],
    };

    /// <summary>Two 2 s scenes (the second fades in), one voice clip, one caption; passes <c>TimelineRules</c> cleanly.</summary>
    public static Timeline Timeline() => new()
    {
        SchemaVersion = 1,
        Id = "test-timeline",
        Title = "Timeline thử",
        Canvas = new TimelineCanvas { Width = 1080, Height = 1920, Fps = 30, Background = "#FFF8E7" },
        DurationMs = 4000,
        Assets =
        [
            new TimelineAsset { Id = "font_caption", Type = AssetType.Font, Path = "assets/fonts/caption.ttf" },
            new TimelineAsset { Id = "img_s1", Type = AssetType.Image, Path = "assets/images/s1.png" },
            new TimelineAsset { Id = "voice_s1_1", Type = AssetType.Audio, Path = "assets/voice/s1-1.wav", DurationMs = 1500 },
            new TimelineAsset { Id = "img_s2", Type = AssetType.Image, Path = "assets/images/s2.png" },
        ],
        CaptionStyles = new Dictionary<string, TimelineCaptionStyle> { ["main"] = TimelineStyle() },
        Scenes =
        [
            TimelineScene("s1", 0, 2000, "img_s1") with
            {
                Voice = [new AudioClip { AssetId = "voice_s1_1", StartMs = 150 }],
                Captions = [new Caption { Text = "Xin chào", StartMs = 150, EndMs = 1650, StyleId = "main" }],
            },
            TimelineScene("s2", 2000, 2000, "img_s2", new TimelineTransition { Type = TransitionType.Fade, DurationMs = 200 }),
        ],
        Music = [],
        Audio = new TimelineAudio { TargetLufs = -14, TruePeakDb = -1.5, DuckMusicUnderVoice = true },
    };
}
