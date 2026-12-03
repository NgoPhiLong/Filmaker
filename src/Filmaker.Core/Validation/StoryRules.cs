using Filmaker.Core.Models;
using Filmaker.Core.Studio;
using Filmaker.Core.Timelines;

namespace Filmaker.Core.Validation;

/// <summary>Cross-document checks of a story against the brand and character bibles.</summary>
public static class StoryRules
{
    public const double DurationDriftTolerance = 0.2;

    public static void Check(Story story, StudioLibrary library, IssueSink sink)
    {
        var brand = library.Brand;
        var cast = story.Cast.ToHashSet(StringComparer.Ordinal);

        if (story.Presentation?.Fps is { } fps && fps is not (12 or 15 or 24 or 25 or 30 or 50 or 60))
        {
            sink.Error("STORY_LAYER_FPS", "/presentation/fps", "FPS nhiều lớp phải là 12, 15, 24, 25, 30, 50 hoặc 60.");
        }

        for (var i = 0; i < story.Cast.Count; i++)
        {
            var id = story.Cast[i];
            if (library.FindCharacter(id) is null && !library.BrokenCharacterIds.Contains(id))
            {
                sink.Error("STORY_UNKNOWN_CHARACTER", $"/cast/{i}", $"Không có nhân vật '{id}' (cần characters/{id}/character.json).");
            }
        }

        CharacterRules.ReportDuplicates(story.Scenes.Select(s => s.Id), "/scenes", "STORY_DUPLICATE_SCENE", "Scene", sink);

        foreach (var speaker in story.Voice?.Speakers?.Keys ?? [])
        {
            if (speaker != Story.Narrator && !cast.Contains(speaker))
            {
                sink.Warning("STORY_VOICE_UNKNOWN_SPEAKER", "/voice/speakers", $"Giọng được gán cho '{speaker}' nhưng người nói này không phải 'narrator' và không có trong /cast.");
            }
        }

        if (story.MusicId is { } musicId)
        {
            var music = brand.Audio.MusicLibrary.FirstOrDefault(m => m.Id == musicId);
            if (music is null)
            {
                sink.Error("STORY_UNKNOWN_MUSIC", "/musicId", $"Nhạc '{musicId}' không có trong brand.audio.musicLibrary.");
            }
            else if (music.File is null)
            {
                sink.Warning("STORY_MUSIC_NO_FILE", "/musicId", $"Nhạc '{musicId}' chưa có file; video sẽ không có nhạc nền (hoặc dùng --music).");
            }
        }

        var target = story.Format.TargetDurationSec;
        if (target < brand.Video.MinDurationSec || target > brand.Video.MaxDurationSec)
        {
            sink.Error("STORY_TARGET_DURATION", "/format/targetDurationSec",
                $"Thời lượng mục tiêu {target:0.#}s nằm ngoài khoảng {brand.Video.MinDurationSec:0.#}–{brand.Video.MaxDurationSec:0.#}s của brand.");
        }

        if (!string.Equals(story.Language, brand.Content.Language, StringComparison.OrdinalIgnoreCase))
        {
            sink.Warning("STORY_LANGUAGE", "/language", $"Ngôn ngữ '{story.Language}' khác ngôn ngữ của brand '{brand.Content.Language}'.");
        }

        var totalMs = 0;
        for (var i = 0; i < story.Scenes.Count; i++)
        {
            var scene = story.Scenes[i];
            var path = $"/scenes/{i}";
            CheckCharacters(scene, path, cast, library, sink);
            CheckDialogue(scene, path, cast, sink);
            CheckPresentation(scene, path, story.Presentation is not null, library, sink);

            if (scene.Motion is { } motion && !brand.MotionPresets.ContainsKey(motion))
            {
                sink.Error("STORY_UNKNOWN_MOTION", $"{path}/motion", $"Motion '{motion}' không có trong brand.motionPresets ({string.Join(", ", brand.MotionPresets.Keys)}).");
            }

            if (scene.TransitionIn is { } transition)
            {
                if (!brand.Transitions.ContainsKey(transition))
                {
                    sink.Error("STORY_UNKNOWN_TRANSITION", $"{path}/transitionIn", $"Transition '{transition}' không có trong brand.transitions ({string.Join(", ", brand.Transitions.Keys)}).");
                }
                else if (i == 0)
                {
                    sink.Warning("STORY_FIRST_TRANSITION", $"{path}/transitionIn", "Scene đầu tiên không có gì để chuyển cảnh từ đó; transitionIn bị bỏ qua.");
                }
            }

            var sfx = scene.Sfx ?? [];
            for (var k = 0; k < sfx.Count; k++)
            {
                var item = brand.Audio.SfxLibrary.FirstOrDefault(s => s.Id == sfx[k].Id);
                if (item is null)
                {
                    sink.Error("STORY_UNKNOWN_SFX", $"{path}/sfx/{k}/id", $"SFX '{sfx[k].Id}' không có trong brand.audio.sfxLibrary.");
                }
                else if (item.File is null)
                {
                    sink.Warning("STORY_SFX_NO_FILE", $"{path}/sfx/{k}/id", $"SFX '{sfx[k].Id}' chưa có file; sẽ bị bỏ qua khi dựng.");
                }
            }

            var plan = SceneTiming.EstimatePlan(scene, library);
            totalMs += plan.DurationMs;
            if (plan.DurationMs > brand.Timing.MaxSceneMs)
            {
                sink.Warning("STORY_SCENE_TOO_LONG", path, $"Scene '{scene.Id}' ước tính {plan.DurationMs / 1000.0:0.0}s > {brand.Timing.MaxSceneMs / 1000.0:0.0}s; nên tách scene.");
            }

            if (i == 0 && scene.Beat == Beat.Hook && plan.DurationMs > brand.Timing.MaxHookMs)
            {
                sink.Warning("STORY_HOOK_TOO_LONG", path, $"Hook ước tính {plan.DurationMs / 1000.0:0.0}s > {brand.Timing.MaxHookMs / 1000.0:0.0}s; người xem có thể lướt qua.");
            }
        }

        if (story.Scenes.Count > 0 && story.Scenes[0].Beat != Beat.Hook)
        {
            sink.Warning("STORY_HOOK_FIRST", "/scenes/0/beat", "Scene đầu tiên nên là hook.");
        }

        if (!story.Scenes.Any(s => s.Beat == Beat.Cta))
        {
            sink.Warning("STORY_NO_CTA", "/scenes", "Chưa có scene CTA (kêu gọi hành động) ở cuối video.");
        }

        var targetMs = target * 1000;
        if (Math.Abs(totalMs - targetMs) > targetMs * DurationDriftTolerance)
        {
            sink.Warning("STORY_DURATION_DRIFT", "/format/targetDurationSec",
                $"Tổng thời lượng ước tính {totalMs / 1000.0:0.0}s lệch hơn {DurationDriftTolerance:P0} so với mục tiêu {target:0.#}s.");
        }
    }

    private static void CheckCharacters(StoryScene scene, string path, HashSet<string> cast, StudioLibrary library, IssueSink sink)
    {
        for (var j = 0; j < scene.Characters.Count; j++)
        {
            var appearance = scene.Characters[j];
            var itemPath = $"{path}/characters/{j}";
            if (!cast.Contains(appearance.CharacterId))
            {
                sink.Error("STORY_CHARACTER_NOT_IN_CAST", $"{itemPath}/characterId", $"Nhân vật '{appearance.CharacterId}' chưa có trong /cast.");
                continue;
            }

            if (library.FindCharacter(appearance.CharacterId) is not { } character)
            {
                continue;
            }

            if (character.FindExpression(appearance.Expression) is null)
            {
                sink.Error("STORY_UNKNOWN_EXPRESSION", $"{itemPath}/expression",
                    $"'{character.Id}' không có biểu cảm '{appearance.Expression}' ({string.Join(", ", character.Expressions.Select(e => e.Id))}).");
            }

            if (appearance.Pose is { } pose && character.FindPose(pose) is null)
            {
                sink.Error("STORY_UNKNOWN_POSE", $"{itemPath}/pose",
                    $"'{character.Id}' không có tư thế '{pose}' ({string.Join(", ", character.Poses.Select(p => p.Id))}).");
            }
        }
    }

    private static void CheckDialogue(StoryScene scene, string path, HashSet<string> cast, IssueSink sink)
    {
        var onScreen = scene.Characters.Select(c => c.CharacterId).ToHashSet(StringComparer.Ordinal);
        for (var k = 0; k < scene.Dialogue.Count; k++)
        {
            var speaker = scene.Dialogue[k].Speaker;
            if (speaker == Story.Narrator)
            {
                continue;
            }

            if (!cast.Contains(speaker))
            {
                sink.Error("STORY_UNKNOWN_SPEAKER", $"{path}/dialogue/{k}/speaker", $"Người nói '{speaker}' không phải 'narrator' và không có trong /cast.");
            }
            else if (!onScreen.Contains(speaker))
            {
                sink.Warning("STORY_SPEAKER_OFFSCREEN", $"{path}/dialogue/{k}/speaker", $"'{speaker}' nói nhưng không xuất hiện trong scene '{scene.Id}' (thoại ngoài khung hình).");
            }
        }
    }

    private static void CheckPresentation(StoryScene scene, string path, bool enabled, StudioLibrary library, IssueSink sink)
    {
        if (scene.Characters.Count > 1 && enabled)
        {
            sink.Error("STORY_LAYER_CHARACTERS", $"{path}/characters", "Chế độ nhiều lớp hiện hỗ trợ tối đa một nhân vật Long trong mỗi scene.");
        }

        var presentation = scene.Presentation;
        if (presentation is null) return;
        var presentationPath = $"{path}/presentation";
        if (!enabled)
        {
            sink.Warning("STORY_PRESENTATION_DISABLED", presentationPath, "Thiết lập lớp chưa được bật ở cấp story.");
        }

        if (!Enum.IsDefined(presentation.Background))
        {
            sink.Error("STORY_LAYER_BACKGROUND", $"{presentationPath}/background", "Lựa chọn nền không hợp lệ.");
        }

        if (presentation.BackgroundPath is { } backgroundPath)
        {
            if (!AssetConventions.IsSafeRelativePath(backgroundPath))
                sink.Error("STORY_LAYER_PATH", $"{presentationPath}/backgroundPath", "Đường dẫn nền không hợp lệ.");
            if (presentation.Background is PresentationBackground.Plain or PresentationBackground.Design)
                sink.Warning("STORY_LAYER_BACKGROUND_IGNORED", $"{presentationPath}/backgroundPath", "File nền không được dùng với lựa chọn nền hiện tại.");
        }

        var seen = new HashSet<int>();
        var character = scene.Characters.Count == 1 ? library.FindCharacter(scene.Characters[0].CharacterId) : null;
        var beats = presentation.Beats ?? [];
        for (var i = 0; i < beats.Count; i++)
        {
            var beat = beats[i];
            var itemPath = $"{presentationPath}/beats/{i}";
            var validLine = scene.Dialogue.Count == 0 ? beat.Line == 0 : beat.Line >= 1 && beat.Line <= scene.Dialogue.Count;
            if (!validLine)
                sink.Error("STORY_LAYER_LINE", $"{itemPath}/line", "Mốc tư thế phải tham chiếu câu thoại có trong scene (hoặc 0 nếu scene không có thoại).");
            if (!seen.Add(beat.Line))
                sink.Error("STORY_LAYER_DUPLICATE_BEAT", $"{itemPath}/line", $"Câu {beat.Line} có nhiều thiết lập tư thế.");
            if (beat.StartMs < 0)
                sink.Error("STORY_LAYER_RANGE", $"{itemPath}/startMs", "Mốc tư thế không thể âm.");
            if (beat.Position is { } position && !Enum.IsDefined(position))
                sink.Error("STORY_LAYER_POSITION", $"{itemPath}/position", "Vị trí nhân vật không hợp lệ.");
            if (character is not null && beat.Pose is { } pose && character.FindPose(pose) is null)
                sink.Error("STORY_UNKNOWN_POSE", $"{itemPath}/pose", $"'{character.Id}' không có tư thế '{pose}'.");
            if (character is not null && beat.Expression is { } expression && character.FindExpression(expression) is null)
                sink.Error("STORY_UNKNOWN_EXPRESSION", $"{itemPath}/expression", $"'{character.Id}' không có biểu cảm '{expression}'.");
            if (scene.Characters.Count == 0 && (beat.Pose is not null || beat.Expression is not null || beat.Visible == true))
                sink.Error("STORY_LAYER_NO_CHARACTER", itemPath, "Scene chưa khai báo nhân vật để áp dụng tư thế.");
        }

        var elements = presentation.Elements ?? [];
        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            var itemPath = $"{presentationPath}/elements/{i}";
            if ((element.Text is null) == (element.Image is null))
                sink.Error("STORY_LAYER_ELEMENT_TYPE", itemPath, "Mỗi lớp bổ sung phải có đúng một nội dung chữ hoặc ảnh.");
            if (element.Text is { } text && (string.IsNullOrWhiteSpace(text) || text.Length > 80))
                sink.Error("STORY_LAYER_TEXT", $"{itemPath}/text", "Chữ lớp bổ sung phải có nội dung và tối đa 80 ký tự.");
            if (element.Image is { } image && (!AssetConventions.IsSafeRelativePath(image)
                || !AssetConventions.ImageExtensions.Contains(Path.GetExtension(image), StringComparer.OrdinalIgnoreCase)))
                sink.Error("STORY_LAYER_PATH", $"{itemPath}/image", "Đường dẫn ảnh lớp không hợp lệ.");
            if (element.Line is { } line && (line < 1 || line > scene.Dialogue.Count))
                sink.Error("STORY_LAYER_LINE", $"{itemPath}/line", "Lớp bổ sung phải tham chiếu câu thoại có trong scene.");
            if (element.StartMs < 0 || element.EndMs is <= 0
                || (element.StartMs is { } start && element.EndMs is { } end && start >= end))
                sink.Error("STORY_LAYER_RANGE", itemPath, "Thời điểm bắt đầu và kết thúc của lớp không hợp lệ.");
            if (!double.IsFinite(element.X) || !double.IsFinite(element.Y)
                || !double.IsFinite(element.Width) || !double.IsFinite(element.Height)
                || element.X < 0 || element.Y < 0 || element.Width <= 0 || element.Height <= 0
                || element.X + element.Width > 1.000001 || element.Y + element.Height > 1.000001)
            {
                sink.Error("STORY_LAYER_BOUNDS", itemPath, "Vị trí và kích thước của lớp phải nằm trong khung hình.");
            }

            if (element.AnimateIn == LayerEntrance.Move)
                sink.Error("STORY_LAYER_ANIMATION", $"{itemPath}/animateIn", "'move' chỉ dùng cho nhân vật (beats), không dùng cho lớp bổ sung.");
        }
    }
}
