using System.Text.Json;

namespace LongAnimation.Core.Studio;

public sealed record StoryEntry(string Path, string Title, bool HasPrompts, bool HasTimeline);

public sealed class StudioCatalog
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public StudioCatalog(string root)
    {
        Root = Path.GetFullPath(root);
        if (!File.Exists(Path.Combine(Root, "brand", "brand.json")))
        {
            throw new InvalidOperationException($"Không tìm thấy brand\\brand.json trong studio: {Root}");
        }
    }

    public string Root { get; }

    public static string FindDefaultRoot(string start)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(start)); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "studio", "brand", "brand.json")))
            {
                return Path.Combine(directory.FullName, "studio");
            }

            if (File.Exists(Path.Combine(directory.FullName, "brand", "brand.json")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Không tìm thấy studio. Hãy chỉ định đường dẫn bằng --studio.");
    }

    public IReadOnlyList<StoryEntry> List()
    {
        var stories = new List<StoryEntry>();
        Scan(Root, stories);
        return stories.OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public string ResolveStory(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
        {
            throw new ArgumentException("Hãy chọn một story.");
        }

        var match = List().FirstOrDefault(s => string.Equals(s.Path, relative, PathComparison));
        return match is null
            ? throw new ArgumentException("Story không tồn tại trong studio. Hãy tải lại danh sách.")
            : Path.Combine(Root, match.Path);
    }

    private void Scan(string directory, List<StoryEntry> stories)
    {
        var story = Path.Combine(directory, "story.json");
        if (File.Exists(story) && new FileInfo(story).LinkTarget is null)
        {
            string title;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(story));
                title = document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("title", out var value)
                    && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? "(Không có tiêu đề)"
                    : "(Không có tiêu đề)";
            }
            catch (JsonException)
            {
                title = "(Story JSON không hợp lệ)";
            }

            stories.Add(new StoryEntry(
                Path.GetRelativePath(Root, story), title,
                File.Exists(Path.Combine(directory, "prompts.md")),
                File.Exists(Path.Combine(directory, "timeline.json"))));
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith('.') || name is "assets" or "output" or "bin" or "obj"
                || new DirectoryInfo(child).LinkTarget is not null)
            {
                continue;
            }

            Scan(child, stories);
        }
    }
}
