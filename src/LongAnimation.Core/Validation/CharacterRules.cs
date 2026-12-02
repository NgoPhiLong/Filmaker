using LongAnimation.Core.Models;

namespace LongAnimation.Core.Validation;

public static class CharacterRules
{
    public static void Check(Character character, string filePath, IssueSink sink, bool checkFiles)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        if (string.Equals(Path.GetFileName(filePath), "character.json", StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(directory) != character.Id)
        {
            sink.Error("CHARACTER_ID_MISMATCH", "/id", $"Id '{character.Id}' phải trùng tên thư mục '{Path.GetFileName(directory)}'.");
        }

        ReportDuplicates(character.Expressions.Select(e => e.Id), "/expressions", "CHARACTER_DUPLICATE_EXPRESSION", "Biểu cảm", sink);
        ReportDuplicates(character.Poses.Select(p => p.Id), "/poses", "CHARACTER_DUPLICATE_POSE", "Tư thế", sink);

        if (character.Status == CharacterStatus.Draft)
        {
            sink.Warning("CHARACTER_DRAFT", "/status", $"Nhân vật '{character.Id}' vẫn là bản nháp; duyệt rồi đổi status thành \"approved\".");
        }

        if (character.ReferenceImages.Count == 0)
        {
            sink.Warning("CHARACTER_NO_REFERENCE", "/referenceImages", "Chưa có ảnh tham chiếu; ảnh AI sẽ khó giữ nhân vật nhất quán.");
        }

        if (!checkFiles)
        {
            return;
        }

        for (var i = 0; i < character.ReferenceImages.Count; i++)
        {
            var reference = character.ReferenceImages[i];
            var full = Path.Combine(directory, reference.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                sink.Error("FILE_MISSING", $"/referenceImages/{i}/path", $"Không tìm thấy ảnh tham chiếu '{reference.Path}'.");
            }
        }
    }

    internal static void ReportDuplicates(IEnumerable<string> ids, string path, string code, string label, IssueSink sink)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var id in ids)
        {
            if (!seen.Add(id))
            {
                sink.Error(code, $"{path}/{index}/id", $"{label} '{id}' bị khai báo trùng.");
            }

            index++;
        }
    }
}
