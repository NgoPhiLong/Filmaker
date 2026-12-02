using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using LongAnimation.Core.Models;

namespace LongAnimation.Media;

public sealed record RenderOptions
{
    public static readonly IReadOnlyList<string> Presets =
        ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"];

    /// <summary>Output MP4; defaults to <c>{timeline folder}/output/{timeline id}.mp4</c>.</summary>
    public string? OutputPath { get; init; }

    /// <summary>Keeps the work folder (graphs, captions, mixed audio) for debugging.</summary>
    public bool KeepWork { get; init; }

    public string Preset { get; init; } = "medium";
    public int Crf { get; init; } = 18;
}

public enum RenderStage { Prepare, AudioMix, Loudness, Video, Verify }

public sealed record RenderProgress(RenderStage Stage, double? Fraction = null);

public sealed record RenderResult
{
    public required string OutputPath { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Fps { get; init; }
    public required int TotalFrames { get; init; }
    public required double DurationSeconds { get; init; }
    public LoudnessReport? Loudness { get; init; }

    /// <summary>Work folder, if it was kept.</summary>
    public string? WorkDirectory { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }
    public required TimeSpan Elapsed { get; init; }
}

public sealed class RenderException(string message, string? workDirectory = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Work folder kept for inspection after a failure.</summary>
    public string? WorkDirectory { get; } = workDirectory;
}

/// <summary>
/// Renders a validated timeline to H.264/AAC MP4 in three FFmpeg passes: audio mix → loudness measurement →
/// video (still motion, clips, transitions, burned-in captions) muxed with the normalised mix; then verifies the
/// frame count, canvas and final loudness of the file.
/// </summary>
public sealed class VideoRenderer(FfmpegTools tools)
{
    public const string SubtitleFileName = "captions.ass";
    public const string FontsDirectoryName = "fonts";
    public const string MixFileName = "mix.wav";
    public const string AudioGraphFileName = "audio_graph.txt";
    public const string VideoGraphFileName = "video_graph.txt";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string DefaultOutputPath(Timeline timeline, string timelinePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(timelinePath))!, "output", timeline.Id + ".mp4");

    public async Task<RenderResult> RenderAsync(
        Timeline timeline,
        string timelinePath,
        RenderOptions options,
        IProgress<RenderProgress>? progress,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        if (!RenderOptions.Presets.Contains(options.Preset))
        {
            throw new RenderException($"Preset x264 không hợp lệ: '{options.Preset}' (dùng: {string.Join(", ", RenderOptions.Presets)}).");
        }

        if (options.Crf is < 0 or > 51)
        {
            throw new RenderException($"CRF phải trong khoảng 0–51 (nhận {options.Crf}).");
        }

        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(timelinePath))!;
        var plan = FilterGraphBuilder.PlanFrames(timeline);
        var visuals = ResolveVisuals(timeline, baseDirectory);
        var overlays = ResolveOverlays(timeline, baseDirectory, visuals.Count);
        var audioInputs = ResolveAudio(timeline, baseDirectory);
        var fonts = timeline.Assets.Where(a => a.Type == AssetType.Font).Select(a => ResolveFile(baseDirectory, a)).ToList();
        var hasCaptions = timeline.Scenes.Any(s => s.Captions.Count > 0);

        var output = Path.GetFullPath(options.OutputPath ?? DefaultOutputPath(timeline, timelinePath));
        var outputDirectory = Path.GetDirectoryName(output)!;
        var work = Path.Combine(outputDirectory, $".work-{timeline.Id}");
        var partial = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(output) + ".partial.mp4");
        var warnings = new List<string>();
        var succeeded = false;
        try
        {
            progress?.Report(new RenderProgress(RenderStage.Prepare));
            Directory.CreateDirectory(outputDirectory);
            SafeFileSystem.DeleteDirectory(work);
            Directory.CreateDirectory(work);
            if (hasCaptions)
            {
                var fontsDirectory = Directory.CreateDirectory(Path.Combine(work, FontsDirectoryName)).FullName;
                foreach (var font in fonts)
                {
                    File.Copy(font, Path.Combine(fontsDirectory, Path.GetFileName(font)), overwrite: true);
                }

                await File.WriteAllTextAsync(Path.Combine(work, SubtitleFileName), AssSubtitleWriter.Write(timeline), Utf8NoBom, cancellationToken).ConfigureAwait(false);
            }

            // Pass 1: audio mix.
            progress?.Report(new RenderProgress(RenderStage.AudioMix));
            var mix = FilterGraphBuilder.BuildAudioMix(audioInputs, plan.TotalSeconds, timeline.Audio.DuckMusicUnderVoice);
            await File.WriteAllTextAsync(Path.Combine(work, AudioGraphFileName), mix.Graph, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            await RunFfmpegAsync(
                "Trộn âm thanh",
                [.. Quiet, .. mix.InputArguments, "-/filter_complex", AudioGraphFileName, "-map", $"[{FilterGraphBuilder.AudioOutput}]",
                 "-c:a", "pcm_f32le", "-ar", Invariant(FilterGraphBuilder.SampleRate), MixFileName],
                work, null, cancellationToken).ConfigureAwait(false);

            // Pass 2: loudness measurement (EBU R128) → linear gain plan.
            LoudnormMeasurement? source = null;
            LoudnessPlan? loudnessPlan = null;
            if (timeline.Audio.Normalize != false && audioInputs.Count > 0)
            {
                progress?.Report(new RenderProgress(RenderStage.Loudness));
                source = await MeasureLoudnessAsync(MixFileName, timeline.Audio, work, cancellationToken).ConfigureAwait(false);
                if (source is null)
                {
                    warnings.Add("Không đo được độ to (âm thanh gần như im lặng) — bỏ qua chuẩn hóa loudness.");
                }
                else
                {
                    loudnessPlan = LoudnessPlan.Create(source, timeline.Audio);
                }
            }

            // Pass 3: video + final audio.
            progress?.Report(new RenderProgress(RenderStage.Video, 0));
            var graph = FilterGraphBuilder.BuildVideoGraph(
                    timeline,
                    plan,
                    visuals.Select(v => v.Type).ToList(),
                    hasCaptions ? SubtitleFileName : null,
                    hasCaptions ? FontsDirectoryName : null,
                    overlays.ToDictionary(item => item.Id, item => item.InputIndex, StringComparer.Ordinal))
                + ";\n" + FilterGraphBuilder.BuildFinalAudio(visuals.Count + overlays.Count, plan.TotalSeconds, loudnessPlan);
            await File.WriteAllTextAsync(Path.Combine(work, VideoGraphFileName), graph, Utf8NoBom, cancellationToken).ConfigureAwait(false);

            var fps = timeline.Canvas.Fps;
            var arguments = new List<string>(Quiet) { "-nostats", "-progress", "pipe:1" };
            if (overlays.Count > 0) arguments.AddRange(["-filter_complex_threads", "1"]);
            foreach (var (path, _) in visuals)
            {
                arguments.AddRange(["-i", path]);
            }

            foreach (var overlay in overlays) arguments.AddRange(["-i", overlay.Path]);
            arguments.AddRange(["-i", MixFileName, "-/filter_complex", VideoGraphFileName,
                "-map", $"[{FilterGraphBuilder.VideoOutput}]", "-map", $"[{FilterGraphBuilder.AudioOutput}]",
                "-c:v", "libx264", "-preset", options.Preset, "-crf", Invariant(options.Crf), "-pix_fmt", "yuv420p",
                "-r", Invariant(fps), "-fps_mode", "cfr", "-g", Invariant(2 * fps),
                "-c:a", "aac", "-b:a", "192k", "-ar", Invariant(FilterGraphBuilder.SampleRate),
                "-frames:v", Invariant(plan.TotalFrames), "-movflags", "+faststart", partial]);
            var totalMicroseconds = plan.TotalSeconds * 1_000_000;
            await RunFfmpegAsync("Dựng video", arguments, work, line =>
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && long.TryParse(line.AsSpan("out_time_us=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                {
                    progress?.Report(new RenderProgress(RenderStage.Video, Math.Clamp(microseconds / totalMicroseconds, 0, 1)));
                }
            }, cancellationToken).ConfigureAwait(false);
            progress?.Report(new RenderProgress(RenderStage.Video, 1));

            SafeFileSystem.MoveFile(partial, output);

            // Verification: exact frame count, canvas and audio presence.
            progress?.Report(new RenderProgress(RenderStage.Verify));
            var probe = await ProcessRunner.RunAsync(
                tools.FfprobePath,
                ["-v", "error", "-count_packets", "-show_entries", "stream=codec_type,width,height,nb_read_packets", "-of", "json", output],
                null, null, cancellationToken).ConfigureAwait(false);
            var check = probe.ExitCode == 0 ? ParseVerification(probe.StandardOutput) : null;
            if (check?.VideoFrames is not { } frames)
            {
                throw new RenderException($"Không kiểm tra được file xuất: {probe.ErrorTail(3)}", work);
            }

            if (Math.Abs(frames - plan.TotalFrames) > 1)
            {
                warnings.Add($"Số khung hình {frames} khác dự kiến {plan.TotalFrames}.");
            }

            if (check.Width != timeline.Canvas.Width || check.Height != timeline.Canvas.Height)
            {
                warnings.Add($"Kích thước {check.Width}x{check.Height} khác canvas {timeline.Canvas.Width}x{timeline.Canvas.Height}.");
            }

            if (!check.HasAudio)
            {
                warnings.Add("File xuất không có luồng âm thanh.");
            }

            LoudnessReport? loudness = null;
            if (source is not null && loudnessPlan is not null)
            {
                var measured = await MeasureLoudnessAsync(output, timeline.Audio, work, cancellationToken).ConfigureAwait(false);
                loudness = new LoudnessReport(source, loudnessPlan, measured);
                warnings.AddRange(LoudnessWarnings(measured, timeline.Audio));
            }

            succeeded = true;
            return new RenderResult
            {
                OutputPath = output,
                Width = timeline.Canvas.Width,
                Height = timeline.Canvas.Height,
                Fps = fps,
                TotalFrames = frames,
                DurationSeconds = plan.TotalSeconds,
                Loudness = loudness,
                WorkDirectory = options.KeepWork ? work : null,
                Warnings = warnings,
                Elapsed = stopwatch.Elapsed,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            throw new RenderException(ex.Message, work, ex);
        }
        finally
        {
            if (!succeeded)
            {
                SafeFileSystem.TryDeleteFile(partial);
            }
            else if (!options.KeepWork)
            {
                SafeFileSystem.TryDeleteDirectory(work);
            }
        }
    }

    internal sealed record VerificationInfo(int? VideoFrames, int? Width, int? Height, bool HasAudio);

    internal static VerificationInfo ParseVerification(string json)
    {
        using var document = JsonDocument.Parse(json);
        int? frames = null, width = null, height = null;
        var hasAudio = false;
        if (document.RootElement.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var stream in streams.EnumerateArray())
            {
                var type = stream.TryGetProperty("codec_type", out var codecType) ? codecType.GetString() : null;
                if (type == "video" && frames is null)
                {
                    frames = ReadInt(stream, "nb_read_packets");
                    width = ReadInt(stream, "width");
                    height = ReadInt(stream, "height");
                }
                else if (type == "audio")
                {
                    hasAudio = true;
                }
            }
        }

        return new VerificationInfo(frames, width, height, hasAudio);
    }

    /// <summary>Allowed deviation of the encoded file from the loudness target (LU) and true-peak limit (dB).</summary>
    internal const double LoudnessToleranceLu = 1.0;
    internal const double TruePeakToleranceDb = 0.5;

    internal static IEnumerable<string> LoudnessWarnings(LoudnormMeasurement? measured, TimelineAudio audio)
    {
        if (measured is null)
        {
            yield return "Không đo lại được độ to của file xuất.";
            yield break;
        }

        if (measured.InputI < audio.TargetLufs - LoudnessToleranceLu)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"Video nhỏ hơn mục tiêu {audio.TargetLufs - measured.InputI:0.0} LU ({measured.InputI:0.0} LUFS), thường do đỉnh âm SFX/nhạc quá cao so với giọng — giảm gain SFX/nhạc hoặc thu giọng to hơn.");
        }
        else if (measured.InputI > audio.TargetLufs + LoudnessToleranceLu)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"Video to hơn mục tiêu {measured.InputI - audio.TargetLufs:0.0} LU ({measured.InputI:0.0} LUFS).");
        }

        if (measured.InputTp > audio.TruePeakDb + TruePeakToleranceDb)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"True peak của file xuất là {measured.InputTp:0.0} dBTP, vượt giới hạn {audio.TruePeakDb:0.0} dBTP.");
        }
    }

    private static readonly string[] Quiet = ["-hide_banner", "-nostdin", "-y", "-loglevel", "error"];

    private async Task<LoudnormMeasurement?> MeasureLoudnessAsync(string input, TimelineAudio audio, string workDirectory, CancellationToken cancellationToken)
    {
        var result = await RunFfmpegAsync(
            "Đo độ to",
            ["-hide_banner", "-nostdin", "-nostats", "-i", input, "-vn", "-af", FilterGraphBuilder.LoudnormMeasureFilter(audio), "-f", "null", "-"],
            workDirectory, null, cancellationToken).ConfigureAwait(false);
        return LoudnormMeasurement.Parse(result.StandardError);
    }

    private async Task<ProcessResult> RunFfmpegAsync(
        string stage,
        IEnumerable<string> arguments,
        string workDirectory,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunAsync(tools.FfmpegPath, arguments, workDirectory, onOutputLine, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new RenderException($"{stage} thất bại (ffmpeg mã {result.ExitCode}):{Environment.NewLine}{result.ErrorTail()}", workDirectory);
        }

        return result;
    }

    private static List<(string Path, AssetType Type)> ResolveVisuals(Timeline timeline, string baseDirectory)
    {
        var visuals = new List<(string, AssetType)>(timeline.Scenes.Count);
        foreach (var scene in timeline.Scenes)
        {
            var asset = timeline.FindAsset(scene.Visual.AssetId)
                ?? throw new RenderException($"Scene '{scene.Id}': không có asset '{scene.Visual.AssetId}'.");
            if (asset.Type is not (AssetType.Image or AssetType.Video))
            {
                throw new RenderException($"Scene '{scene.Id}': asset '{asset.Id}' không phải ảnh hoặc video.");
            }

            visuals.Add((ResolveFile(baseDirectory, asset), asset.Type));
        }

        return visuals;
    }

    private sealed record OverlayInput(string Id, string Path, int InputIndex);

    private static List<OverlayInput> ResolveOverlays(Timeline timeline, string baseDirectory, int firstInput)
    {
        var inputs = new List<OverlayInput>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scene in timeline.Scenes)
        {
            foreach (var overlay in scene.Overlays ?? [])
            {
                if (!seen.Add(overlay.AssetId)) continue;
                var asset = timeline.FindAsset(overlay.AssetId)
                    ?? throw new RenderException($"Scene '{scene.Id}': không có asset lớp '{overlay.AssetId}'.");
                if (asset.Type != AssetType.Image)
                {
                    throw new RenderException($"Scene '{scene.Id}': asset lớp '{asset.Id}' không phải ảnh.");
                }

                inputs.Add(new OverlayInput(asset.Id, ResolveFile(baseDirectory, asset), firstInput + inputs.Count));
            }
        }

        return inputs;
    }

    private static List<AudioInput> ResolveAudio(Timeline timeline, string baseDirectory)
    {
        var inputs = new List<AudioInput>();
        string Audio(string assetId, string owner)
        {
            var asset = timeline.FindAsset(assetId) ?? throw new RenderException($"{owner}: không có asset '{assetId}'.");
            return asset.Type == AssetType.Audio
                ? ResolveFile(baseDirectory, asset)
                : throw new RenderException($"{owner}: asset '{assetId}' không phải âm thanh.");
        }

        foreach (var scene in timeline.Scenes)
        {
            foreach (var clip in scene.Voice)
            {
                inputs.Add(new AudioInput(Audio(clip.AssetId, $"Scene '{scene.Id}'"), AudioBus.Voice, scene.StartMs + clip.StartMs, clip.GainDb ?? 0));
            }

            foreach (var clip in scene.Sfx)
            {
                inputs.Add(new AudioInput(Audio(clip.AssetId, $"Scene '{scene.Id}'"), AudioBus.Sfx, scene.StartMs + clip.StartMs, clip.GainDb ?? 0));
            }
        }

        foreach (var cue in timeline.Music)
        {
            inputs.Add(new AudioInput(Audio(cue.AssetId, "Nhạc nền"), AudioBus.Music, cue.StartMs, cue.GainDb, cue));
        }

        return inputs;
    }

    private static string ResolveFile(string baseDirectory, TimelineAsset asset)
    {
        var path = Path.GetFullPath(Path.Combine(baseDirectory, asset.Path));
        return File.Exists(path) ? path : throw new RenderException($"Thiếu file của asset '{asset.Id}': {asset.Path}");
    }

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && int.TryParse(
            value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var number)
            ? number
            : null;

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
