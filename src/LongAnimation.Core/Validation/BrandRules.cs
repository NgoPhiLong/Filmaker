using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Core.Validation;

public static class BrandRules
{
    public static void Check(Brand brand, string brandDirectory, IssueSink sink, bool checkFiles)
    {
        CharacterRules.ReportDuplicates(brand.Fonts.Select(f => f.Id), "/fonts", "BRAND_DUPLICATE_ID", "Font", sink);
        CharacterRules.ReportDuplicates(brand.Audio.SfxLibrary.Select(f => f.Id), "/audio/sfxLibrary", "BRAND_DUPLICATE_ID", "SFX", sink);
        CharacterRules.ReportDuplicates(brand.Audio.MusicLibrary.Select(f => f.Id), "/audio/musicLibrary", "BRAND_DUPLICATE_ID", "Nhạc", sink);

        var video = brand.Video;
        if (video.MinDurationSec > video.MaxDurationSec)
        {
            sink.Error("BRAND_DURATION_RANGE", "/video", "minDurationSec phải ≤ maxDurationSec.");
        }

        if (brand.Timing.MinSceneMs > brand.Timing.MaxSceneMs)
        {
            sink.Error("BRAND_TIMING_RANGE", "/timing", "minSceneMs phải ≤ maxSceneMs.");
        }

        var safe = video.SafeArea;
        if (safe.Top + safe.Bottom >= video.Height || safe.Left + safe.Right >= video.Width)
        {
            sink.Error("BRAND_SAFE_AREA", "/video/safeArea", "Safe area chiếm hết khung hình.");
        }

        foreach (var (key, style) in brand.CaptionStyles)
        {
            var path = $"/captionStyles/{key}";
            if (brand.FindFont(style.FontId) is null)
            {
                sink.Error("BRAND_UNKNOWN_FONT", $"{path}/fontId", $"Font '{style.FontId}' không có trong /fonts.");
            }

            var outside = style.Position switch
            {
                CaptionPosition.Bottom => style.MarginV < safe.Bottom,
                CaptionPosition.Top => style.MarginV < safe.Top,
                _ => false,
            };
            if (outside || (style.MarginL ?? safe.Left) < safe.Left || (style.MarginR ?? safe.Right) < safe.Right)
            {
                sink.Warning("BRAND_CAPTION_OUTSIDE_SAFE_AREA", path, $"Kiểu chữ '{key}' có lề nằm ngoài safe area; chữ có thể bị UI nền tảng che.");
            }
        }

        RequireKey(brand.CaptionStyles, brand.Defaults.CaptionStyle, "/defaults/captionStyle", "BRAND_UNKNOWN_STYLE", "Kiểu chữ", sink);
        RequireKey(brand.CaptionStyles, brand.Defaults.OnScreenTextStyle, "/defaults/onScreenTextStyle", "BRAND_UNKNOWN_STYLE", "Kiểu chữ", sink);
        RequireKey(brand.Transitions, brand.Defaults.Transition, "/defaults/transition", "BRAND_UNKNOWN_TRANSITION", "Transition", sink);
        for (var i = 0; i < brand.Defaults.MotionCycle.Count; i++)
        {
            RequireKey(brand.MotionPresets, brand.Defaults.MotionCycle[i], $"/defaults/motionCycle/{i}", "BRAND_UNKNOWN_MOTION", "Motion", sink);
        }

        foreach (var (key, motion) in brand.MotionPresets)
        {
            if (MotionMath.NeedsClamp(motion))
            {
                sink.Warning("BRAND_MOTION_CLAMPED", $"/motionPresets/{key}", $"Motion '{key}' có tâm khung nhìn vượt ra ngoài ảnh ở mức zoom đã chọn; sẽ bị kẹp lại khi dựng.");
            }
        }

        foreach (var (key, transition) in brand.Transitions)
        {
            if (transition.Type != TransitionType.Cut && transition.DurationMs < 1)
            {
                sink.Error("BRAND_TRANSITION_DURATION", $"/transitions/{key}/durationMs", $"Transition '{key}' cần durationMs > 0.");
            }
        }

        if (!checkFiles)
        {
            return;
        }

        for (var i = 0; i < brand.Fonts.Count; i++)
        {
            RequireFile(brandDirectory, brand.Fonts[i].File, $"/fonts/{i}/file", sink);
        }

        for (var i = 0; i < brand.Audio.SfxLibrary.Count; i++)
        {
            if (brand.Audio.SfxLibrary[i].File is { } file)
            {
                RequireFile(brandDirectory, file, $"/audio/sfxLibrary/{i}/file", sink);
            }
        }

        for (var i = 0; i < brand.Audio.MusicLibrary.Count; i++)
        {
            if (brand.Audio.MusicLibrary[i].File is { } file)
            {
                RequireFile(brandDirectory, file, $"/audio/musicLibrary/{i}/file", sink);
            }
        }
    }

    private static void RequireKey<T>(IReadOnlyDictionary<string, T> map, string key, string path, string code, string label, IssueSink sink)
    {
        if (!map.ContainsKey(key))
        {
            sink.Error(code, path, $"{label} '{key}' chưa được khai báo.");
        }
    }

    private static void RequireFile(string directory, string relativePath, string path, IssueSink sink)
    {
        if (!File.Exists(Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar))))
        {
            sink.Error("FILE_MISSING", path, $"Không tìm thấy file '{relativePath}'.");
        }
    }
}
