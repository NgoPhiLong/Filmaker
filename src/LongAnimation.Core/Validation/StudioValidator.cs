using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;

namespace LongAnimation.Core.Validation;

/// <summary>Validates one document or every studio document under a folder, sharing the loaded library.</summary>
public sealed class StudioValidator(ValidationReport report, bool checkFiles)
{
    private static readonly string[] IgnoredFolders = ["output", "schemas", "bin", "obj", "node_modules"];

    private readonly Dictionary<string, StudioLibrary?> _libraries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _validated = new(StringComparer.OrdinalIgnoreCase);

    public int DocumentCount => _validated.Count;

    public void ValidatePath(string path)
    {
        var full = Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            ValidateDirectory(full);
        }
        else if (File.Exists(full))
        {
            var kind = DetectKind(full);
            if (kind is null)
            {
                report.For(full).Error("UNKNOWN_DOCUMENT", "", "Không nhận ra loại tài liệu (đặt tên brand.json/character.json/story.json/timeline.json hoặc khai báo $schema).");
                return;
            }

            ValidateFile(full, kind.Value);
        }
        else
        {
            report.For(full).Error("FILE_MISSING", "", "Không tìm thấy file hoặc thư mục.");
        }
    }

    public void ValidateFile(string fullPath, DocumentKind kind)
    {
        if (_validated.Contains(fullPath))
        {
            return;
        }

        switch (kind)
        {
            case DocumentKind.Brand:
            case DocumentKind.Character:
                var root = StudioLibrary.FindRoot(fullPath);
                if (root is not null && IsLibraryFile(root, fullPath))
                {
                    GetLibrary(root);
                }
                else
                {
                    ValidateStandalone(fullPath, kind);
                }

                break;
            case DocumentKind.Story:
                ValidateStory(fullPath);
                break;
            case DocumentKind.Timeline:
                ValidateTimeline(fullPath);
                break;
        }

        _validated.Add(fullPath);
    }

    /// <summary>Loads (once per studio root) and validates the brand + characters.</summary>
    public StudioLibrary? GetLibrary(string root)
    {
        if (_libraries.TryGetValue(root, out var cached))
        {
            return cached;
        }

        var library = StudioLibrary.Load(root, report, checkFiles);
        _libraries[root] = library;
        _validated.Add(Path.Combine(root, "brand", "brand.json"));
        var charactersRoot = Path.Combine(root, StudioLibrary.CharactersFolder);
        if (Directory.Exists(charactersRoot))
        {
            foreach (var folder in Directory.EnumerateDirectories(charactersRoot))
            {
                _validated.Add(Path.Combine(folder, "character.json"));
            }
        }

        return library;
    }

    public Story? ValidateStory(string fullPath)
    {
        var sink = report.For(fullPath);
        var story = DocumentLoader.Load<Story>(fullPath, DocumentKind.Story, sink);
        _validated.Add(fullPath);
        if (story is null)
        {
            return null;
        }

        var root = StudioLibrary.FindRoot(fullPath);
        if (root is null)
        {
            sink.Error("STUDIO_NOT_FOUND", "", "Không tìm thấy thư mục studio (thư mục cha có brand/brand.json).");
            return null;
        }

        var library = GetLibrary(root);
        if (library is null)
        {
            sink.Error("STUDIO_INVALID", "", "Brand bible đang có lỗi nên chưa kiểm tra được story.");
            return null;
        }

        StoryRules.Check(story, library, sink);
        return story;
    }

    public Timeline? ValidateTimeline(string fullPath)
    {
        var sink = report.For(fullPath);
        var timeline = DocumentLoader.Load<Timeline>(fullPath, DocumentKind.Timeline, sink);
        _validated.Add(fullPath);
        if (timeline is not null)
        {
            TimelineRules.Check(timeline, Path.GetDirectoryName(fullPath)!, sink, checkFiles);
        }

        return timeline;
    }

    private void ValidateDirectory(string directory)
    {
        var root = StudioLibrary.FindRoot(directory);
        if (root is not null && IsInside(root, directory))
        {
            GetLibrary(root);
        }

        foreach (var file in EnumerateDocuments(directory))
        {
            if (DetectKind(file) is { } kind)
            {
                ValidateFile(file, kind);
            }
        }
    }

    private void ValidateStandalone(string fullPath, DocumentKind kind)
    {
        var sink = report.For(fullPath);
        if (kind == DocumentKind.Brand)
        {
            var brand = DocumentLoader.Load<Brand>(fullPath, kind, sink);
            if (brand is not null)
            {
                BrandRules.Check(brand, Path.GetDirectoryName(fullPath)!, sink, checkFiles);
            }
        }
        else
        {
            var character = DocumentLoader.Load<Character>(fullPath, kind, sink);
            if (character is not null)
            {
                CharacterRules.Check(character, fullPath, sink, checkFiles);
            }
        }
    }

    private static DocumentKind? DetectKind(string fullPath)
    {
        var byName = SchemaValidator.DetectKindFromFileName(fullPath);
        if (byName is not null)
        {
            return byName;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fullPath));
            return SchemaValidator.DetectKind(fullPath, document.RootElement);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            return null;
        }
    }

    private static IEnumerable<string> EnumerateDocuments(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            yield return file;
        }

        foreach (var child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith('.') || IgnoredFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in EnumerateDocuments(child))
            {
                yield return file;
            }
        }
    }

    private static bool IsLibraryFile(string root, string fullPath)
    {
        var brand = Path.Combine(root, "brand", "brand.json");
        if (string.Equals(fullPath, brand, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var parent = Path.GetDirectoryName(Path.GetDirectoryName(fullPath));
        return string.Equals(Path.GetFileName(fullPath), "character.json", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parent, Path.Combine(root, StudioLibrary.CharactersFolder), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }
}
