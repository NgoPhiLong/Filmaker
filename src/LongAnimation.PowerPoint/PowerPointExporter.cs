using System.Diagnostics;
using System.Runtime.ExceptionServices;
using LongAnimation.Core.PowerPoint;

namespace LongAnimation.PowerPoint;

internal sealed record PowerPointExportProgress(string Message, int Percent);
internal sealed record PowerPointExportResult(string OutputPath, IReadOnlyList<string> Warnings);

internal sealed class PowerPointExporter(object application)
{
    public async Task<PowerPointExportResult> ExportAsync(
        object presentation, string outputPath, int width, int fps,
        IProgress<PowerPointExportProgress> progress, CancellationToken cancellationToken)
    {
        var target = Path.GetFullPath(outputPath);
        if (!string.Equals(Path.GetExtension(target), ".mp4", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("File đầu ra phải có đuôi .mp4.");
        if (width is not (270 or 540 or 1080))
            throw new InvalidOperationException("Kích thước video không được hỗ trợ.");
        var targetState = DestinationState.Read(target);
        var workspace = Path.Combine(Path.GetTempPath(), "LongAnimation-PowerPoint-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(workspace) || File.Exists(workspace))
            throw new IOException($"Thư mục tạm đã tồn tại: '{workspace}'.");
        Directory.CreateDirectory(workspace);
        PowerPointNativePresentation? native = null;
        var warnings = new List<string>();
        Exception? failure = null;
        try
        {
            progress.Report(new PowerPointExportProgress("Đang đọc slide và tạo bản sao...", 1));
            cancellationToken.ThrowIfCancellationRequested();
            var capture = PowerPointHost.Capture(presentation);
            warnings.AddRange(capture.Warnings);
            var source = Path.Combine(workspace, "source.pptx");
            PowerPointHost.SaveCopy(presentation, source);
            cancellationToken.ThrowIfCancellationRequested();
            native = new PowerPointNativePresentation(application);

            var slides = new List<object>(capture.Slides.Count);
            var durations = new List<IReadOnlyList<int>>();
            var recordings = new List<IReadOnlyList<object?>>();
            var missingVoice = 0;
            var hasVoice = false;
            foreach (var slide in capture.Slides)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var renderSlide = native.AddSlide(slide.Index);
                slides.Add(renderSlide);
                var slideDurations = new List<int>();
                var slideRecordings = new List<object?>();
                for (var lineIndex = 0; lineIndex < slide.Settings.Lines.Count; lineIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var line = slide.Settings.Lines[lineIndex];
                    if (string.IsNullOrWhiteSpace(line.AudioPath))
                    {
                        slideDurations.Add(PowerPointTimelinePlanner.EstimateLineMs(line.Text));
                        slideRecordings.Add(null);
                        missingVoice++;
                        continue;
                    }

                    var audioSource = ResolveAudioPath(line.AudioPath, capture.Directory, slide.Index, lineIndex + 1);
                    if (string.Equals(audioSource, target, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Slide {slide.Index}, câu {lineIndex + 1}: file đầu ra trùng file giọng.");
                    if (!File.Exists(audioSource))
                        throw new FileNotFoundException($"Slide {slide.Index}, câu {lineIndex + 1}: không tìm thấy file giọng.", audioSource);
                    var copied = Path.Combine(workspace, $"voice_{slide.Index}_{lineIndex + 1}{Path.GetExtension(audioSource)}");
                    await CopyFileAsync(audioSource, copied, cancellationToken);
                    var voice = PowerPointNativePresentation.AddVoice(renderSlide, copied, slide.Index, lineIndex + 1);
                    slideDurations.Add(voice.DurationMs);
                    slideRecordings.Add(voice.Shape);
                    hasVoice = true;
                }

                durations.Add(slideDurations);
                recordings.Add(slideRecordings);
            }

            if (missingVoice > 0)
                warnings.Add($"{missingVoice} câu chưa có file giọng: thời gian được ước tính và không có tiếng thoại.");
            var plans = PowerPointTimelinePlanner.Plan(capture.Slides, durations, fps);
            var height = checked(width * 16 / 9);
            var fit = PowerPointTimelineBuilder.Fit(capture.SlideWidth, capture.SlideHeight, width, height);
            if (Math.Abs(capture.SlideWidth / capture.SlideHeight - 9.0 / 16) > 0.001)
                warnings.Add("Slide không phải 9:16: toàn bộ slide được thu vừa khung dọc, có thể có viền; không cắt hình.");
            warnings.Add("PowerPoint có thể làm tròn kích thước, FPS và thời lượng video.");
            if (hasVoice) warnings.Add("Âm lượng giọng giữ theo file gốc, không được chuẩn hóa tự động.");

            var total = plans.Sum(plan => plan.Snapshots.Count);
            var complete = 0;
            for (var i = 0; i < plans.Count; i++)
            {
                var plan = plans[i];
                var images = new List<string>(plan.Snapshots.Count);
                for (var stateIndex = 0; stateIndex < plan.Snapshots.Count; stateIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var state = plan.Snapshots[stateIndex];
                    var snapshot = Path.Combine(workspace, $"snapshot_{i + 1}_{stateIndex + 1}.pptx");
                    var pngPath = Path.Combine(workspace, $"slide_{i + 1}_state_{stateIndex + 1}.png");
                    progress.Report(new PowerPointExportProgress(
                        $"Đang xuất slide {i + 1}/{plans.Count}, trạng thái {stateIndex + 1}/{plan.Snapshots.Count}...",
                        10 + 45 * complete / total));
                    await Task.Run(() => PowerPointPackageSnapshot.Create(source, snapshot, plan.Slide.Index, state.Visibility), cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    PowerPointHost.ExportSlide(application, snapshot, plan.Slide.Index, pngPath, fit.Width, fit.Height);
                    File.Delete(snapshot);
                    images.Add(pngPath);
                    complete++;
                    await Task.Yield();
                }

                var events = PowerPointNativePlanner.Plan(plan, recordings[i].Select(voice => voice is not null).ToArray(), fps);
                PowerPointNativePresentation.PrepareSlide(slides[i], plan, events, images, recordings[i], fit);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var rendered = Path.Combine(workspace, "render.mp4");
            progress.Report(new PowerPointExportProgress("PowerPoint đang tạo video...", 60));
            native.StartVideo(Path.Combine(workspace, "render.pptx"), rendered, height, fps);
            await WaitForVideoAsync(native, progress, cancellationToken);
            PowerPointVideoFile.Validate(rendered);
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new PowerPointExportProgress("Đang lưu file MP4...", 97));
            await PublishAsync(rendered, target, targetState, cancellationToken);
            progress.Report(new PowerPointExportProgress("Đã xuất video.", 100));
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        var cleanupErrors = new List<Exception>();
        if (native is not null)
        {
            try { native.Close(); }
            catch (Exception ex) { cleanupErrors.Add(ex); }
        }

        try { Directory.Delete(workspace, recursive: true); }
        catch (Exception ex) { cleanupErrors.Add(ex); }
        if (cleanupErrors.Count > 0)
        {
            var detail = string.Join("; ", cleanupErrors.Select(error => error.Message));
            if (failure is not null)
                throw new InvalidOperationException(
                    $"Xuất video không hoàn tất: {failure.Message}. Không dọn được dữ liệu tạm tại '{workspace}': {detail}",
                    new AggregateException(new[] { failure }.Concat(cleanupErrors)));
            warnings.Add($"Đã xuất video nhưng không dọn hết dữ liệu tạm tại '{workspace}': {detail}");
        }

        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return new PowerPointExportResult(target, warnings);
    }

    private static async Task WaitForVideoAsync(
        PowerPointNativePresentation native, IProgress<PowerPointExportProgress> progress, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        var cancelReported = false;
        while (true)
        {
            var status = native.VideoStatus;
            if (status == 3) break;
            if (status == 4) throw new InvalidOperationException("PowerPoint không tạo được video. Hãy kiểm tra file giọng và thử lại.");
            if (status is not (0 or 1 or 2) || (status == 0 && timer.Elapsed > TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException($"PowerPoint không bắt đầu xuất video (trạng thái {status}).");
            if (cancellationToken.IsCancellationRequested && !cancelReported)
            {
                progress.Report(new PowerPointExportProgress(
                    "Đã yêu cầu hủy; chờ PowerPoint hoàn tất video tạm, file đích sẽ không được lưu.", 60));
                cancelReported = true;
            }

            await Task.Delay(500);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private static string ResolveAudioPath(string path, string? presentationDirectory, int slide, int line)
    {
        if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
        if (presentationDirectory is null)
            throw new InvalidOperationException($"Slide {slide}, câu {line}: hãy lưu bài trình chiếu trước khi dùng đường dẫn giọng tương đối.");
        return Path.GetFullPath(Path.Combine(presentationDirectory, path));
    }

    private static async Task CopyFileAsync(
        string source, string destination, CancellationToken cancellationToken, Action? onCreated = null)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        onCreated?.Invoke();
        await input.CopyToAsync(output, cancellationToken);
    }

    private static async Task PublishAsync(string source, string target, DestinationState expected, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(target) ?? throw new InvalidOperationException("Đường dẫn đầu ra không hợp lệ.");
        var staging = Path.Combine(directory, ".longanimation-" + Guid.NewGuid().ToString("N") + ".mp4");
        var stagingCreated = false;
        Exception? failure = null;
        try
        {
            await CopyFileAsync(source, staging, cancellationToken, () => stagingCreated = true);
            cancellationToken.ThrowIfCancellationRequested();
            if (DestinationState.Read(target) != expected)
                throw new IOException("File đích đã thay đổi trong khi xuất. Hãy chọn lại đường dẫn và xuất lại.");
            File.Move(staging, target, overwrite: expected.Exists);
        }
        catch (Exception ex) { failure = ex; }

        try { if (stagingCreated) File.Delete(staging); }
        catch (Exception ex)
        {
            if (failure is not null)
                throw new IOException($"Không lưu được video: {failure.Message}. Không xóa được file tạm '{staging}': {ex.Message}",
                    new AggregateException(failure, ex));
            throw new IOException($"Không xóa được file tạm '{staging}': {ex.Message}", ex);
        }

        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed record DestinationState(bool Exists, long Length, DateTime LastWriteUtc, DateTime CreationUtc)
    {
        public static DestinationState Read(string path)
        {
            var file = new FileInfo(path);
            return file.Exists
                ? new DestinationState(true, file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc)
                : new DestinationState(false, 0, default, default);
        }
    }
}
