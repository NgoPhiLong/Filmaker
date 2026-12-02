using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Validation;

namespace LongAnimation.Core.Timelines;

public static class SceneCompositionBuilder
{
    private static readonly IReadOnlyDictionary<string, (string File, double Floor)> Backgrounds = new Dictionary<string, (string, double)>(StringComparer.Ordinal)
    {
        ["bedroom"] = ("bedroom.jpg", 0.89),
        ["workspace"] = ("workspace.jpg", 0.89),
        ["living_room"] = ("living_room.jpeg", 0.89),
        ["kitchen"] = ("kitchen.jpg", 0.82),
        ["cafe"] = ("cafe.jpg", 0.82),
        ["street"] = ("street.jpg", 0.80),
    };

    private static readonly IReadOnlyDictionary<string, string> ExpressionAliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["excited"] = "happy",
        ["smirk"] = "mischievous",
        ["determined"] = "confident",
    };

    private static readonly IReadOnlyDictionary<string, string> PoseAliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["lying_on_bed"] = "sleeping",
    };

    public static SceneComposition? Build(StoryScene scene, string studioRoot, BrandVideo video, IssueSink sink, string path)
    {
        var id = scene.BackgroundId ?? GuessBackground(scene.Location);
        if (id is null)
        {
            sink.Error("BUILD_BACKGROUND_UNKNOWN", $"{path}/backgroundId",
                $"Không xác định được bối cảnh cho scene '{scene.Id}'. Hãy đặt backgroundId: bedroom, workspace, living_room, kitchen, cafe, street hoặc plain.");
            return null;
        }

        if (scene.BackgroundId is null)
        {
            sink.Warning("BUILD_BACKGROUND_INFERRED", $"{path}/location", $"Scene '{scene.Id}' dùng bối cảnh '{id}' theo location; kiểm tra lại hoặc đặt backgroundId.");
        }

        string? background = null;
        var floor = 0.80;
        if (id != "plain")
        {
            if (!Backgrounds.TryGetValue(id, out var design))
            {
                sink.Error("BUILD_BACKGROUND_UNKNOWN", $"{path}/backgroundId", $"Bối cảnh '{id}' không có trong bộ thiết kế.");
                return null;
            }

            background = Path.Combine(studioRoot, "visuals", "backgrounds", design.File);
            floor = design.Floor;
            if (!File.Exists(background))
            {
                sink.Error("BUILD_BACKGROUND_MISSING", $"{path}/backgroundId", $"Không tìm thấy ảnh bối cảnh '{background}'.");
                return null;
            }
        }

        var layers = new List<CompositeLayer>();
        sink.Warning("BUILD_COMPOSE_APPROXIMATION", path,
            $"Scene '{scene.Id}' dùng ảnh ghép tĩnh; action, đạo cụ và tương tác với bối cảnh không được tự tạo. Hãy xem lại bố cục.");
        var close = scene.Camera is CameraShot.ExtremeCloseUp or CameraShot.CloseUp or CameraShot.MediumCloseUp;
        for (var index = 0; index < scene.Characters.Count; index++)
        {
            var character = scene.Characters[index];
            var itemPath = $"{path}/characters/{index}";
            if (character.CharacterId != "long")
            {
                sink.Error("BUILD_COMPOSE_CHARACTER", itemPath, $"Chưa có bộ hình ghép cho nhân vật '{character.CharacterId}'.");
                return null;
            }

            var expression = ExpressionAliases.GetValueOrDefault(character.Expression, character.Expression);
            var pose = character.Pose is null ? null : PoseAliases.GetValueOrDefault(character.Pose, character.Pose);
            var spriteRoot = Path.Combine(studioRoot, "visuals", "characters", "long");
            var posePath = pose is null ? null : Path.Combine(spriteRoot, "poses", pose + ".png");
            var isFace = close || posePath is null || !File.Exists(posePath);
            var image = isFace ? Path.Combine(spriteRoot, "expressions", expression + ".png") : posePath!;
            if (!File.Exists(image))
            {
                sink.Error("BUILD_COMPOSE_SPRITE", itemPath, $"Không có ảnh {(isFace ? "biểu cảm" : "tư thế")} phù hợp: '{image}'.");
                return null;
            }

            if (isFace && !close)
            {
                sink.Warning("BUILD_COMPOSE_POSE", itemPath, $"Không có hình toàn thân cho tư thế '{character.Pose ?? "(không chọn)"}'; dùng biểu cảm '{expression}'.");
            }
            else if (isFace && character.Pose is not null)
            {
                sink.Warning("BUILD_COMPOSE_POSE", itemPath, $"Cảnh cận mặt dùng biểu cảm '{expression}', không thể hiện tư thế '{character.Pose}'.");
            }
            else if (!isFace)
            {
                sink.Warning("BUILD_COMPOSE_EXPRESSION", itemPath, $"Dùng ảnh tư thế '{pose}' với biểu cảm có sẵn trong ảnh; không ghép riêng biểu cảm '{character.Expression}'.");
            }

            if (isFace && expression != character.Expression)
            {
                sink.Warning("BUILD_COMPOSE_EXPRESSION", itemPath, $"Không có ảnh biểu cảm '{character.Expression}'; dùng '{expression}'.");
            }

            if (!isFace && pose != character.Pose)
            {
                sink.Warning("BUILD_COMPOSE_POSE", itemPath, $"Không có ảnh tư thế '{character.Pose}'; dùng '{pose}'.");
            }

            if (character.Position is StagePosition.Foreground or StagePosition.Background)
            {
                sink.Warning("BUILD_COMPOSE_POSITION", itemPath, $"Vị trí '{character.Position}' được đặt ở giữa; ảnh ghép chưa hỗ trợ chiều sâu.");
            }

            layers.Add(new CompositeLayer(image, character.Position ?? StagePosition.Center, isFace));
        }

        return new SceneComposition(video.Width, video.Height, video.Background, background, floor, layers);
    }

    private static string? GuessBackground(string location)
    {
        if (location.Contains("bedroom", StringComparison.OrdinalIgnoreCase)) return "bedroom";
        if (location.Contains("living room", StringComparison.OrdinalIgnoreCase)) return "living_room";
        if (location.Contains("kitchen", StringComparison.OrdinalIgnoreCase)) return "kitchen";
        if (location.Contains("cafe", StringComparison.OrdinalIgnoreCase) || location.Contains("coffee shop", StringComparison.OrdinalIgnoreCase)) return "cafe";
        if (location.Contains("street", StringComparison.OrdinalIgnoreCase)) return "street";
        if (location.Contains("office", StringComparison.OrdinalIgnoreCase) || location.Contains("workspace", StringComparison.OrdinalIgnoreCase)) return "workspace";
        return null;
    }
}
