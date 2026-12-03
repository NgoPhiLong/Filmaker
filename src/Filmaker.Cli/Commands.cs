using System.Globalization;
using Filmaker.Core.Json;
using Filmaker.Core.Models;
using Filmaker.Core.Prompts;
using Filmaker.Core.Scripts;
using Filmaker.Core.Studio;
using Filmaker.Core.Timelines;
using Filmaker.Core.Validation;
using Filmaker.Media;
using Filmaker.Speech;

namespace Filmaker.Cli;

internal sealed class Commands(ConsoleOutput output)
{
    public const string PromptsMarkdownFileName = "prompts.md";
    public const string PromptsJsonFileName = "prompts.json";

    public int Validate(ParsedCommand command)
    {
        var report = new ValidationReport();
        var validator = new StudioValidator(report, checkFiles: !command.Has("--no-file-check"));
        var targets = command.Positionals.Count > 0 ? command.Positionals : ["."];
        foreach (var target in targets)
        {
            validator.ValidatePath(target);
        }

        output.Issues(report);
        output.Summary(report, $"Đã kiểm tra {validator.DocumentCount} tài liệu");
        return report.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }

    public int Prompts(ParsedCommand command)
    {
        var storyPath = Path.GetFullPath(command.Positionals[0]);
        var report = new ValidationReport();
        var (story, library) = LoadStory(storyPath, report);
        output.Issues(report);
        if (story is null || library is null || report.HasErrors)
        {
            output.Summary(report, "Story chưa hợp lệ");
            return ExitCodes.Failed;
        }

        var storyDirectory = Path.GetDirectoryName(storyPath)!;
        var sheet = ImagePromptBuilder.Build(story, storyDirectory, library);
        var markdownPath = Path.Combine(storyDirectory, PromptsMarkdownFileName);
        var jsonPath = Path.Combine(storyDirectory, PromptsJsonFileName);
        StudioJson.WriteText(markdownPath, ImagePromptBuilder.ToMarkdown(sheet, story, library));
        StudioJson.WriteFile(jsonPath, sheet);
        var voiceLines = sheet.Scenes.Sum(s => s.VoiceLines.Count);
        output.Success($"Đã ghi {ConsoleOutput.RelativePath(markdownPath)} và {PromptsJsonFileName}: {sheet.Scenes.Count} ảnh cần vẽ, {voiceLines} dòng thoại cần thu.");
        return ExitCodes.Ok;
    }

    public async Task<int> VoiceAsync(ParsedCommand command, CancellationToken cancellationToken)
    {
        var storyPath = Path.GetFullPath(command.Positionals[0]);
        var report = new ValidationReport();
        var (story, library) = LoadStory(storyPath, report);
        if (story is null || library is null || report.HasErrors)
        {
            output.Issues(report);
            output.Summary(report, "Story chưa hợp lệ");
            return ExitCodes.Failed;
        }

        var edge = await EdgeTtsCommand.LocateAsync(cancellationToken).ConfigureAwait(false);
        edge = await edge.WithWordsInterpreterAsync(cancellationToken).ConfigureAwait(false);
        if (edge.WordsInterpreter is null)
        {
            output.Warning("Không tìm thấy Python có gói edge-tts ≥ 7 nên không lấy được mốc thời gian từng từ; phụ đề sẽ chia theo số ký tự."
                + " Cập nhật bằng 'python -m pip install -U edge-tts'.");
        }

        output.Info($"Tạo giọng đọc cho '{story.Title}' bằng edge-tts…");
        var generator = new VoiceGenerator(new EdgeTtsClient(edge));
        var result = await generator.GenerateAsync(story, Path.GetDirectoryName(storyPath)!, command.Has("--overwrite"),
            new VoiceProgressPrinter(output), cancellationToken).ConfigureAwait(false);
        var summary = $"{result.Count(VoiceLineState.Generated)} câu mới tạo · {result.Count(VoiceLineState.UpToDate)} câu đã có sẵn"
            + $" · {result.Count(VoiceLineState.Recorded)} câu giữ file tự thu · {result.Count(VoiceLineState.Failed)} câu lỗi";
        if (result.HasFailures)
        {
            output.Error("Chưa tạo đủ giọng: " + summary + ".");
            return ExitCodes.Failed;
        }

        output.Success($"Giọng đọc và phụ đề từng câu nằm trong {AssetConventions.VoiceFolder}: {summary}.");
        return ExitCodes.Ok;
    }

    public async Task<int> BuildTimelineAsync(ParsedCommand command, CancellationToken cancellationToken)
    {
        var result = await BuildAsync(command, FfmpegTools.Locate(), cancellationToken).ConfigureAwait(false);
        return result is null ? ExitCodes.Failed : ExitCodes.Ok;
    }

    public async Task<int> RenderAsync(ParsedCommand command, CancellationToken cancellationToken)
    {
        var options = ParseRenderOptions(command);
        var tools = FfmpegTools.Locate();
        var timelinePath = Path.GetFullPath(command.Positionals[0]);
        var report = new ValidationReport();
        var timeline = new StudioValidator(report, checkFiles: true).ValidateTimeline(timelinePath);
        output.Issues(report);
        if (timeline is null || report.HasErrors)
        {
            output.Summary(report, "Timeline chưa hợp lệ");
            return ExitCodes.Failed;
        }

        return await RenderTimelineAsync(timeline, timelinePath, options, tools, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ProduceAsync(ParsedCommand command, CancellationToken cancellationToken)
    {
        var options = ParseRenderOptions(command);
        var tools = FfmpegTools.Locate();
        var build = await BuildAsync(command, tools, cancellationToken).ConfigureAwait(false);
        if (build is null)
        {
            return ExitCodes.Failed;
        }

        output.Line();
        return await RenderTimelineAsync(build.Timeline, build.TimelinePath, options, tools, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TimelineBuildResult?> BuildAsync(ParsedCommand command, FfmpegTools tools, CancellationToken cancellationToken)
    {
        var storyPath = Path.GetFullPath(command.Positionals[0]);
        var report = new ValidationReport();
        var (story, library) = LoadStory(storyPath, report);
        if (story is null || library is null || report.HasErrors)
        {
            output.Issues(report);
            output.Summary(report, "Story chưa hợp lệ");
            return null;
        }

        output.Info($"Dựng timeline cho '{story.Title}'…");
        var options = new TimelineBuildOptions
        {
            Placeholders = command.Has("--placeholders"),
            Compose = command.Has("--compose"),
            MusicFile = command.Value("--music") is { } music ? Path.GetFullPath(music) : null,
        };
        var builder = new TimelineBuilder(new FfprobeMediaProbe(tools), new FfmpegPlaceholderGenerator(tools), new FfmpegSceneImageComposer(tools));
        var result = await builder.BuildAsync(story, storyPath, library, options, report.For(storyPath), cancellationToken).ConfigureAwait(false);
        if (result is not null)
        {
            StudioJson.WriteFile(result.TimelinePath, result.Timeline);

            // Self-check: the written file must pass the same schema + rules as a hand-made timeline.
            new StudioValidator(report, checkFiles: true).ValidateTimeline(result.TimelinePath);
        }

        output.Issues(report);
        if (result is null || report.HasErrors)
        {
            output.Summary(report, "Không dựng được timeline");
            return null;
        }

        var timeline = result.Timeline;
        output.Success($"Đã ghi {ConsoleOutput.RelativePath(result.TimelinePath)}: {timeline.Scenes.Count} scene, {Seconds(timeline.DurationMs)} giây.");
        output.Line($"  Giọng đã thu: {result.RecordedVoiceLines}/{result.VoiceLines} dòng"
            + (result.RecordedVoiceLines < result.VoiceLines ? " (dòng thiếu được ước tính thời lượng, video sẽ không có tiếng ở đó)" : ""));
        if (result.PlaceholderScenes.Count > 0)
        {
            output.Warning($"  Placeholder: {string.Join(", ", result.PlaceholderScenes)} — thay bằng {AssetConventions.ImagesFolder}/<scene>.png rồi chạy lại.");
        }

        return result;
    }

    private async Task<int> RenderTimelineAsync(Timeline timeline, string timelinePath, RenderOptions options, FfmpegTools tools, CancellationToken cancellationToken)
    {
        output.Info($"Render '{timeline.Title}' ({timeline.Canvas.Width}x{timeline.Canvas.Height}, {timeline.Canvas.Fps} fps, {Seconds(timeline.DurationMs)} giây)…");
        var renderer = new VideoRenderer(tools);
        RenderResult result;
        try
        {
            result = await renderer.RenderAsync(timeline, timelinePath, options, new RenderProgressPrinter(output), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            output.EndStatus();
        }

        foreach (var warning in result.Warnings)
        {
            output.Warning($"  cảnh báo {warning}");
        }

        output.Success($"Đã xuất {ConsoleOutput.RelativePath(result.OutputPath)}");
        output.Line(string.Create(CultureInfo.CurrentCulture,
            $"  {result.Width}x{result.Height} · {result.Fps} fps · {result.TotalFrames} khung hình · {result.DurationSeconds:0.00} giây · dựng trong {result.Elapsed:mm\\:ss}"));
        if (result.Loudness is { } loudness)
        {
            var final = loudness.Output is { } measured
                ? string.Create(CultureInfo.CurrentCulture, $"{measured.InputI:0.0} LUFS, true peak {measured.InputTp:0.0} dBTP")
                : "không đo lại được";
            output.Line(string.Create(CultureInfo.CurrentCulture,
                $"  Âm lượng: {loudness.Source.InputI:0.0} LUFS, gain {loudness.Plan.GainDb:+0.0;-0.0} dB{(loudness.Plan.UsesLimiter ? " + limiter" : "")} → {final}"
                + $" (mục tiêu {timeline.Audio.TargetLufs:0.0} LUFS, ≤ {timeline.Audio.TruePeakDb:0.0} dBTP)"));
        }

        var cues = SrtWriter.FromTimeline(timeline);
        if (cues.Count > 0)
        {
            var subtitlePath = Path.ChangeExtension(result.OutputPath, ".srt");
            StudioJson.WriteText(subtitlePath, SrtWriter.Write(cues));
            output.Line($"  Phụ đề: {ConsoleOutput.RelativePath(subtitlePath)}");
        }

        if (result.WorkDirectory is not null)
        {
            output.Line($"  Thư mục làm việc: {ConsoleOutput.RelativePath(result.WorkDirectory)}");
        }

        return ExitCodes.Ok;
    }

    private static (Story? Story, StudioLibrary? Library) LoadStory(string storyPath, ValidationReport report)
    {
        var validator = new StudioValidator(report, checkFiles: true);
        var story = validator.ValidateStory(storyPath);
        var root = StudioLibrary.FindRoot(storyPath);
        var library = story is not null && root is not null ? validator.GetLibrary(root) : null;
        return (story, library);
    }

    private static RenderOptions ParseRenderOptions(ParsedCommand command)
    {
        var preset = command.Value("--preset") ?? "medium";
        if (!RenderOptions.Presets.Contains(preset))
        {
            throw new UsageException($"--preset phải là một trong: {string.Join(", ", RenderOptions.Presets)}.");
        }

        return new RenderOptions
        {
            OutputPath = command.Value("--out") is { } outPath ? Path.GetFullPath(outPath) : null,
            KeepWork = command.Has("--keep-work"),
            Preset = preset,
            Crf = command.IntValue("--crf", 0, 51) ?? 18,
        };
    }

    private sealed class VoiceProgressPrinter(ConsoleOutput output) : IProgress<VoiceProgress>
    {
        public void Report(VoiceProgress value)
        {
            var line = value.Result.Line;
            var prefix = $"  [{value.Index}/{value.Total}] {line.Key} ({line.Speaker})";
            switch (value.Result.State)
            {
                case VoiceLineState.Generated:
                    output.Line($"{prefix}: đã tạo {line.AudioFile} · {line.Voice} {line.Rate}");
                    break;
                case VoiceLineState.UpToDate:
                    output.Line($"{prefix}: đã có, bỏ qua" + (value.Result.Message is { } note ? $". {note}" : ""));
                    break;
                case VoiceLineState.Recorded:
                    output.Line($"{prefix}: giữ file tự thu. {value.Result.Message}");
                    break;
                default:
                    output.Error($"{prefix}: {value.Result.Message}");
                    break;
            }
        }
    }

    private static string Seconds(int milliseconds) => (milliseconds / 1000.0).ToString("0.0", CultureInfo.CurrentCulture);
}
