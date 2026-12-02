using System.Globalization;
using System.Text;
using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Core.Prompts;

public sealed record PromptSheet
{
    public required string StoryId { get; init; }
    public required string Title { get; init; }
    public required IReadOnlyList<string> ReferenceImages { get; init; }
    public required IReadOnlyList<ScenePrompt> Scenes { get; init; }
}

public sealed record ScenePrompt
{
    public required string SceneId { get; init; }
    public required Beat Beat { get; init; }
    public required string ImageFile { get; init; }
    public required string Prompt { get; init; }
    public required string NegativePrompt { get; init; }
    public string? OnScreenText { get; init; }
    public required IReadOnlyList<VoiceLinePrompt> VoiceLines { get; init; }
}

public sealed record VoiceLinePrompt
{
    public required string File { get; init; }
    public required string Speaker { get; init; }
    public required string Voice { get; init; }
    public string? Delivery { get; init; }
    public required double Speed { get; init; }
    public required string Text { get; init; }
    public required int EstimatedMs { get; init; }
}

/// <summary>Turns a validated story into image prompts and a voice recording list for external tools.</summary>
public static class ImagePromptBuilder
{
    public static PromptSheet Build(Story story, string storyDirectory, StudioLibrary library)
    {
        var brand = library.Brand;
        var references = story.Cast
            .Select(id => library.Characters.GetValueOrDefault(id))
            .OfType<LoadedCharacter>()
            .SelectMany(c => c.Character.ReferenceImages.Select(r => Relative(storyDirectory, Path.Combine(c.Directory, r.Path))))
            .ToList();

        var scenes = new List<ScenePrompt>(story.Scenes.Count);
        foreach (var scene in story.Scenes)
        {
            var characters = scene.Characters
                .Select(c => (Appearance: c, Character: library.FindCharacter(c.CharacterId)))
                .Where(c => c.Character is not null)
                .ToList();

            var prompt = new StringBuilder();
            prompt.Append(TrimPeriod(brand.VisualStyle.Prompt)).Append(". ");
            foreach (var style in characters.Select(c => c.Character!.ImagePrompt.Style).Distinct(StringComparer.Ordinal))
            {
                prompt.Append(TrimPeriod(style)).Append(". ");
            }

            var camera = CameraPhrase(scene.Camera);
            prompt.Append(char.ToUpperInvariant(camera[0])).Append(camera.AsSpan(1)).Append(", ").Append(TrimPeriod(scene.Location)).Append(". ");
            prompt.Append(TrimPeriod(scene.Action)).Append(". ");
            foreach (var (appearance, character) in characters)
            {
                prompt.Append(TrimPeriod(character!.ImagePrompt.Identity));
                if (character.FindExpression(appearance.Expression) is { } expression)
                {
                    prompt.Append(", ").Append(expression.PromptHint);
                }

                if (appearance.Pose is { } poseId && character.FindPose(poseId) is { } pose)
                {
                    prompt.Append(", ").Append(pose.PromptHint);
                }

                if (appearance.Position is { } position)
                {
                    prompt.Append(", ").Append(PositionPhrase(position));
                }

                prompt.Append(". ");
            }

            prompt.Append("Vertical 9:16 frame; keep faces and key props in the middle of the frame, away from the top 10% and bottom 30%. No text, no letters, no captions, no logos.");

            var negative = SplitTerms(brand.VisualStyle.Negative)
                .Concat(characters.SelectMany(c => SplitTerms(c.Character!.ImagePrompt.Negative)))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            var voiceLines = scene.Dialogue.Select((line, index) => new VoiceLinePrompt
            {
                File = AssetConventions.VoiceFile(scene.Id, index + 1),
                Speaker = line.Speaker,
                Voice = VoiceDescription(line.Speaker, library),
                Delivery = line.Delivery,
                Speed = SceneTiming.SpeedFor(line, library),
                Text = line.Text,
                EstimatedMs = SceneTiming.EstimateLineMs(line, library),
            }).ToList();

            scenes.Add(new ScenePrompt
            {
                SceneId = scene.Id,
                Beat = scene.Beat,
                ImageFile = AssetConventions.ImageFile(scene.Id),
                Prompt = prompt.ToString().Trim(),
                NegativePrompt = string.Join(", ", negative),
                OnScreenText = scene.OnScreenText,
                VoiceLines = voiceLines,
            });
        }

        return new PromptSheet { StoryId = story.Id, Title = story.Title, ReferenceImages = references, Scenes = scenes };
    }

    public static string ToMarkdown(PromptSheet sheet, Story story, StudioLibrary library)
    {
        var brand = library.Brand;
        var md = new StringBuilder();
        md.Append("# Prompt sản xuất: ").AppendLine(sheet.Title).AppendLine();
        md.Append(CultureInfo.InvariantCulture, $"Story `{sheet.StoryId}` · {sheet.Scenes.Count} scene · mục tiêu {story.Format.TargetDurationSec:0.#}s · khung {brand.Video.Width}×{brand.Video.Height}").AppendLine().AppendLine();
        md.AppendLine("> File này được sinh tự động bởi `longanim prompts`; sửa story.json rồi chạy lại thay vì sửa tay.").AppendLine();
        md.AppendLine("## Cách dùng").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"1. Tạo ảnh cho từng scene bằng prompt bên dưới (tỉ lệ 9:16, tối thiểu {brand.Video.Width}×{brand.Video.Height}) và lưu đúng tên file trong `assets/images/` (PNG/JPG/WEBP). Clip video đặt ở `assets/clips/{{sceneId}}.mp4` sẽ được ưu tiên hơn ảnh.");
        md.AppendLine("2. Thu âm hoặc tạo giọng cho từng câu thoại, lưu đúng tên file trong `assets/voice/` (WAV/MP3/M4A/AAC/OGG/FLAC). Scene chưa có giọng sẽ dùng thời lượng ước tính.");
        md.AppendLine("3. Chạy `longanim produce story.json` (thêm `--placeholders` nếu còn thiếu ảnh) để dựng timeline và render MP4.").AppendLine();
        if (sheet.ReferenceImages.Count > 0)
        {
            md.AppendLine("Ảnh tham chiếu nhân vật (đính kèm vào công cụ tạo ảnh nếu hỗ trợ):").AppendLine();
            foreach (var reference in sheet.ReferenceImages)
            {
                md.Append("- `").Append(reference).AppendLine("`");
            }

            md.AppendLine();
        }

        foreach (var scene in sheet.Scenes)
        {
            var storyScene = story.Scenes.First(s => s.Id == scene.SceneId);
            md.Append("## ").Append(scene.SceneId).Append(" · ").AppendLine(scene.Beat.ToString().ToLowerInvariant()).AppendLine();
            if (storyScene.Description is { } description)
            {
                md.AppendLine(description).AppendLine();
            }

            md.Append("**Ảnh:** `").Append(scene.ImageFile).AppendLine("`").AppendLine();
            md.AppendLine("Prompt:").AppendLine().AppendLine("```text").AppendLine(scene.Prompt).AppendLine("```").AppendLine();
            md.AppendLine("Negative prompt:").AppendLine().AppendLine("```text").AppendLine(scene.NegativePrompt).AppendLine("```").AppendLine();
            if (scene.OnScreenText is { } onScreen)
            {
                md.Append("Chữ trên màn hình (render tự thêm, không vẽ vào ảnh): **").Append(onScreen).AppendLine("**").AppendLine();
            }

            if (scene.VoiceLines.Count > 0)
            {
                md.AppendLine("| File giọng | Người nói | Giọng | Cách đọc | Lời thoại | Ước tính |");
                md.AppendLine("|---|---|---|---|---|---|");
                foreach (var line in scene.VoiceLines)
                {
                    md.Append(CultureInfo.InvariantCulture,
                        $"| `{line.File}` | {line.Speaker} | {Cell(line.Voice)} (tốc độ {line.Speed:0.##}) | {Cell(line.Delivery ?? "")} | {Cell(line.Text)} | {line.EstimatedMs / 1000.0:0.0}s |").AppendLine();
                }

                md.AppendLine();
            }
        }

        return md.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    public static string CameraPhrase(CameraShot camera) => camera switch
    {
        CameraShot.ExtremeCloseUp => "extreme close-up shot",
        CameraShot.CloseUp => "close-up shot",
        CameraShot.MediumCloseUp => "medium close-up shot",
        CameraShot.MediumShot => "medium shot",
        CameraShot.MediumWide => "medium wide shot",
        CameraShot.WideShot => "wide establishing shot",
        CameraShot.OverTheShoulder => "over-the-shoulder shot",
        CameraShot.TopDown => "top-down shot",
        CameraShot.Pov => "first-person POV shot",
        _ => "shot",
    };

    private static string PositionPhrase(StagePosition position) => position switch
    {
        StagePosition.Left => "on the left side of the frame",
        StagePosition.Right => "on the right side of the frame",
        StagePosition.Foreground => "in the foreground",
        StagePosition.Background => "in the background",
        _ => "in the center of the frame",
    };

    private static string VoiceDescription(string speaker, StudioLibrary library)
    {
        if (speaker == Story.Narrator)
        {
            var narrator = library.Brand.Audio.NarratorVoice;
            return $"Người dẫn chuyện: {narrator.Description}";
        }

        var character = library.FindCharacter(speaker);
        return character is null ? speaker : $"{character.Name}: {character.Voice.Description}";
    }

    private static IEnumerable<string> SplitTerms(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string TrimPeriod(string text) => text.Trim().TrimEnd('.');

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace('\n', ' ');

    private static string Relative(string fromDirectory, string path) =>
        Path.GetRelativePath(fromDirectory, Path.GetFullPath(path)).Replace('\\', '/');
}
