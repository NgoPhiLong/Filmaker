using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Core.Validation;

/// <summary>Cross-document checks of a story against the brand and character bibles.</summary>
public static class StoryRules
{
    public const double DurationDriftTolerance = 0.2;

    public static void Check(Story story, StudioLibrary library, IssueSink sink)
    {
        var brand = library.Brand;
        var cast = story.Cast.ToHashSet(StringComparer.Ordinal);

        for (var i = 0; i < story.Cast.Count; i++)
        {
            var id = story.Cast[i];
            if (library.FindCharacter(id) is null && !library.BrokenCharacterIds.Contains(id))
            {
                sink.Error("STORY_UNKNOWN_CHARACTER", $"/cast/{i}", $"Không có nhân vật '{id}' (cần characters/{id}/character.json).");
            }
        }

        CharacterRules.ReportDuplicates(story.Scenes.Select(s => s.Id), "/scenes", "STORY_DUPLICATE_SCENE", "Scene", sink);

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
}
