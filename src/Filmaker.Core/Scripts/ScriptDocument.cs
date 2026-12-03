using System.Globalization;
using Filmaker.Core.Json;
using Filmaker.Core.Json.Migrations;
using Filmaker.Core.Models;
using Filmaker.Core.Studio;
using Filmaker.Core.Validation;

namespace Filmaker.Core.Scripts;

public sealed class ScriptException(string message, ValidationReport? report = null) : Exception(message)
{
    public ValidationReport? Report { get; } = report;
}

/// <summary>
/// An editable <c>story.json</c>: load, change scenes/dialogue/voices in memory, validate against the schema
/// and studio rules, then save without clobbering edits made outside the application.
/// </summary>
public sealed class ScriptDocument
{
    private string _original;

    private ScriptDocument(string storyPath, string original, Story story, StudioLibrary library)
    {
        StoryPath = storyPath;
        _original = original;
        Story = story;
        Library = library;
    }

    public string StoryPath { get; }

    public string StoryDirectory => Path.GetDirectoryName(StoryPath)!;

    public StudioLibrary Library { get; }

    public Story Story { get; private set; }

    public bool IsDirty { get; private set; }

    public static ScriptDocument Load(string storyPath)
    {
        var path = Path.GetFullPath(storyPath);
        if (!File.Exists(path))
        {
            throw new ScriptException($"Không tìm thấy kịch bản: {path}");
        }

        var root = StudioLibrary.FindRoot(path)
            ?? throw new ScriptException("Không tìm thấy thư mục studio (thư mục cha có brand/brand.json).");
        var report = new ValidationReport();
        var library = StudioLibrary.Load(root, report, checkFiles: false)
            ?? throw new ScriptException("Brand bible đang có lỗi nên chưa mở được kịch bản." + Describe(report), report);
        var text = File.ReadAllText(path);
        var story = DocumentLoader.Parse<Story>(text, DocumentKind.Story, report.For(path), DocumentMigrator.Default, out var migrated)
            ?? throw new ScriptException("Kịch bản không đúng định dạng story.json." + Describe(report), report);
        // An upgraded older file is saved in the current format on the next save.
        return new ScriptDocument(path, text, story, library) { IsDirty = migrated };
    }

    /// <summary>Schema and studio rules for the current in-memory story.</summary>
    public ValidationReport Validate() => Validate(StudioJson.Serialize(Story));

    public IReadOnlyList<VoiceLine> VoiceLines() => VoiceScript.Lines(Story);

    public void Replace(Story story)
    {
        if (!ReferenceEquals(story, Story))
        {
            Story = story;
            IsDirty = true;
        }
    }

    public void ReplaceScene(int index, StoryScene scene) =>
        Replace(Story with { Scenes = Story.Scenes.Select((item, i) => i == index ? scene : item).ToArray() });

    public void InsertScene(int index, StoryScene scene)
    {
        var scenes = Story.Scenes.ToList();
        scenes.Insert(Math.Clamp(index, 0, scenes.Count), scene);
        Replace(Story with { Scenes = scenes });
    }

    public void RemoveScene(int index)
    {
        if (Story.Scenes.Count <= 1)
        {
            throw new ScriptException("Kịch bản cần ít nhất một scene.");
        }

        var scenes = Story.Scenes.ToList();
        scenes.RemoveAt(index);
        Replace(Story with { Scenes = scenes });
    }

    public void MoveScene(int index, int newIndex)
    {
        if (newIndex < 0 || newIndex >= Story.Scenes.Count || newIndex == index)
        {
            return;
        }

        var scenes = Story.Scenes.ToList();
        var scene = scenes[index];
        scenes.RemoveAt(index);
        scenes.Insert(newIndex, scene);
        Replace(Story with { Scenes = scenes });
    }

    /// <summary>A valid starter scene with an unused id; the caller inserts it.</summary>
    public StoryScene CreateScene()
    {
        var ids = Story.Scenes.Select(scene => scene.Id).ToHashSet(StringComparer.Ordinal);
        var number = Story.Scenes.Count + 1;
        string id;
        do
        {
            id = string.Create(CultureInfo.InvariantCulture, $"s{number++:00}");
        }
        while (ids.Contains(id));

        var character = Story.Cast.Select(Library.FindCharacter).FirstOrDefault(item => item is { Expressions.Count: > 0 });
        return new StoryScene
        {
            Id = id,
            Beat = Beat.Development,
            EstimatedDurationSec = 3,
            Location = "Describe where the scene happens",
            Camera = CameraShot.MediumShot,
            Action = "Describe what the image shows",
            Characters = character is null
                ? []
                : [new SceneCharacter { CharacterId = character.Id, Expression = character.Expressions[0].Id, Position = StagePosition.Center }],
            Dialogue = [],
        };
    }

    public void SetVoices(string? defaultVoice, IReadOnlyDictionary<string, string> speakers)
    {
        var cleaned = speakers
            .Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .ToDictionary(item => item.Key, item => item.Value.Trim(), StringComparer.Ordinal);
        defaultVoice = string.IsNullOrWhiteSpace(defaultVoice) ? null : defaultVoice.Trim();
        var voice = defaultVoice is null && cleaned.Count == 0
            ? null
            : new StoryVoice { Default = defaultVoice, Speakers = cleaned.Count == 0 ? null : cleaned };
        var current = Story.Voice;
        var same = (voice is null && current is null)
            || (voice is not null && current is not null && voice.Default == current.Default
                && (voice.Speakers ?? new Dictionary<string, string>()).OrderBy(item => item.Key, StringComparer.Ordinal)
                    .SequenceEqual((current.Speakers ?? new Dictionary<string, string>()).OrderBy(item => item.Key, StringComparer.Ordinal)));
        if (!same)
        {
            Replace(Story with { Voice = voice });
        }
    }

    public bool ChangedOnDisk()
    {
        try
        {
            return !string.Equals(File.ReadAllText(StoryPath), _original, StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>
    /// Validates and writes the story atomically. <paramref name="imports"/> maps story-relative asset paths to
    /// source files; only the ones the story still references are copied.
    /// </summary>
    public void Save(IReadOnlyDictionary<string, string>? imports = null)
    {
        var serialized = StudioJson.Serialize(Story);
        var report = Validate(serialized);
        if (report.HasErrors)
        {
            throw new ScriptException("Kịch bản còn lỗi nên chưa lưu được." + Describe(report), report);
        }

        if (ChangedOnDisk())
        {
            throw new ScriptException("story.json đã thay đổi bên ngoài ứng dụng. Không ghi đè; hãy tải lại kịch bản.");
        }

        var referenced = Story.Scenes
            .SelectMany(scene => (scene.Presentation?.Elements ?? []).Select(element => element.Image)
                .Append(scene.Presentation?.BackgroundPath))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var copied = new List<string>();
        var temp = StoryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var saved = false;
        try
        {
            foreach (var (relative, source) in (imports ?? new Dictionary<string, string>()).Where(item => referenced.Contains(item.Key)))
            {
                var destination = AssetConventions.ToFullPath(StoryDirectory, relative);
                if (File.Exists(destination))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, overwrite: false);
                copied.Add(destination);
            }

            StudioJson.WriteText(temp, serialized);
            if (ChangedOnDisk())
            {
                throw new ScriptException("story.json đã thay đổi bên ngoài ứng dụng. Không ghi đè; hãy tải lại kịch bản.");
            }

            File.Move(temp, StoryPath, overwrite: true);
            saved = true;
            _original = serialized;
            IsDirty = false;
        }
        finally
        {
            if (!saved)
            {
                File.Delete(temp);
                foreach (var path in copied)
                {
                    File.Delete(path);
                }
            }
        }
    }

    private ValidationReport Validate(string serialized)
    {
        var report = new ValidationReport();
        var sink = report.For(StoryPath);
        var parsed = DocumentLoader.Parse<Story>(serialized, DocumentKind.Story, sink);
        if (parsed is not null)
        {
            StoryRules.Check(parsed, Library, sink);
        }

        return report;
    }

    /// <summary>Most specific errors only: a schema failure also reports every enclosing object, which adds nothing.</summary>
    private static string Describe(ValidationReport report)
    {
        var errors = report.Issues.Where(issue => issue.Severity == Severity.Error).ToArray();
        var lines = errors
            .Where(issue => issue.Code != "SCHEMA" || !errors.Any(other =>
                !ReferenceEquals(other, issue) && other.Code == "SCHEMA" && (other.Path ?? "").StartsWith((issue.Path ?? "") + "/", StringComparison.Ordinal)))
            .Select(issue => string.IsNullOrEmpty(issue.Path) ? $"• {issue.Message}" : $"• {issue.Path}: {issue.Message}")
            .Distinct()
            .ToArray();
        return lines.Length == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, lines.Take(12));
    }
}
