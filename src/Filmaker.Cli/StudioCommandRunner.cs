using System.Globalization;
using System.Text.Json;
using Filmaker.Core.Studio;
using Filmaker.Media;

namespace Filmaker.Cli;

internal sealed record StudioCommandRequest(
    string Action,
    string? Story,
    bool NoFileCheck = false,
    bool Placeholders = false,
    string? Music = null,
    string? Output = null,
    bool KeepWork = false,
    string? Preset = null,
    int Crf = 18,
    bool Compose = false,
    bool Overwrite = false);

internal static class StudioCommandRunner
{
    public static ParsedCommand Parse(StudioCommandRequest request, StudioCatalog catalog)
    {
        var action = request.Action switch
        {
            "validate-studio" or "validate-story" => "validate",
            "prompts" => "prompts",
            "voice" => "voice",
            "build-timeline" => "build-timeline",
            "render" => "render",
            "produce" => "produce",
            _ => throw new ArgumentException("Tác vụ không hợp lệ."),
        };
        var storyPath = request.Action == "validate-studio" ? null : catalog.ResolveStory(request.Story);
        var directory = storyPath is null ? catalog.Root : Path.GetDirectoryName(storyPath)!;
        var target = request.Action switch
        {
            "validate-studio" => catalog.Root,
            "render" => Path.Combine(directory, "timeline.json"),
            _ => storyPath!,
        };
        if (request.Action == "render" && !File.Exists(target))
        {
            throw new ArgumentException("Chưa có timeline.json. Hãy dựng timeline trước.");
        }

        var arguments = new List<string> { target };
        if (action == "validate" && request.NoFileCheck) arguments.Add("--no-file-check");
        if (action == "voice" && request.Overwrite) arguments.Add("--overwrite");
        if (action is "build-timeline" or "produce")
        {
            if (request.Placeholders) arguments.Add("--placeholders");
            if (request.Compose) arguments.Add("--compose");
            if (!string.IsNullOrWhiteSpace(request.Music))
            {
                arguments.Add("--music");
                arguments.Add(Path.GetFullPath(request.Music.Trim(), directory));
            }
        }

        if (action is "render" or "produce")
        {
            if (!string.IsNullOrWhiteSpace(request.Output))
            {
                var output = Path.GetFullPath(request.Output.Trim(), directory);
                if (!string.Equals(Path.GetExtension(output), ".mp4", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("File xuất phải có đuôi .mp4.");
                }

                arguments.Add("--out");
                arguments.Add(output);
            }

            if (request.KeepWork) arguments.Add("--keep-work");
            if (request.Preset is not null && !RenderOptions.Presets.Contains(request.Preset))
            {
                throw new ArgumentException("Preset không hợp lệ.");
            }

            if (request.Crf is < 0 or > 51)
            {
                throw new ArgumentException("CRF phải là số nguyên từ 0 đến 51.");
            }

            arguments.Add("--preset");
            arguments.Add(request.Preset ?? "medium");
            arguments.Add("--crf");
            arguments.Add(request.Crf.ToString(CultureInfo.InvariantCulture));
        }

        return CommandLine.Parse(CommandLine.Find(action)!, arguments);
    }

    public static Task<int> ExecuteAsync(ParsedCommand command, ConsoleOutput output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var commands = new Commands(output);
        return command.Spec.Name switch
        {
            "validate" => Task.FromResult(commands.Validate(command)),
            "prompts" => Task.FromResult(commands.Prompts(command)),
            "voice" => commands.VoiceAsync(command, cancellationToken),
            "build-timeline" => commands.BuildTimelineAsync(command, cancellationToken),
            "render" => commands.RenderAsync(command, cancellationToken),
            "produce" => commands.ProduceAsync(command, cancellationToken),
            _ => throw new ArgumentException("Tác vụ không hợp lệ."),
        };
    }

    public static string? GetVideoPath(ParsedCommand command)
    {
        if (command.Spec.Name is not ("render" or "produce")) return null;
        var directory = Path.GetDirectoryName(command.Positionals[0])!;
        string video;
        if (command.Value("--out") is { } output)
        {
            video = output;
        }
        else
        {
            var timelinePath = command.Spec.Name == "render" ? command.Positionals[0] : Path.Combine(directory, "timeline.json");
            using var timeline = JsonDocument.Parse(File.ReadAllText(timelinePath));
            var id = timeline.RootElement.GetProperty("id").GetString()
                ?? throw new InvalidOperationException("Timeline không có id.");
            video = Path.Combine(directory, "output", id + ".mp4");
        }

        return File.Exists(video) ? video : throw new IOException("Không tìm thấy video đã xuất: " + video);
    }
}
