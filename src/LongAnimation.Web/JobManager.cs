using System.Text;
using LongAnimation.Cli;
using LongAnimation.Core.Studio;
using LongAnimation.Media;

namespace LongAnimation.Web;

internal sealed record JobRequest(
    string Action,
    string? Story,
    bool NoFileCheck = false,
    bool Placeholders = false,
    string? Music = null,
    string? Output = null,
    bool KeepWork = false,
    string? Preset = null,
    int Crf = 18,
    bool Compose = false)
{
    public StudioCommandRequest ToCommandRequest() =>
        new(Action, Story, NoFileCheck, Placeholders, Music, Output, KeepWork, Preset, Crf, Compose);
}

internal sealed record JobSnapshot(Guid Id, string Action, string? Story, string Status, string Log, int? ExitCode, bool HasVideo);

internal sealed class JobManager(StudioCatalog catalog, ILogger<JobManager> logger, IHostApplicationLifetime lifetime)
{
    private readonly Lock _gate = new();
    private Job? _current;
    private Task? _execution;

    public JobSnapshot? Current()
    {
        lock (_gate)
        {
            return _current?.Snapshot();
        }
    }

    public JobSnapshot? Find(Guid id)
    {
        lock (_gate)
        {
            return _current?.Id == id ? _current.Snapshot() : null;
        }
    }

    public string? Video(Guid id)
    {
        lock (_gate)
        {
            return _current?.Id == id ? _current.VideoPath : null;
        }
    }

    public JobSnapshot Start(JobRequest request)
    {
        var command = StudioCommandRunner.Parse(request.ToCommandRequest(), catalog);

        lock (_gate)
        {
            if (lifetime.ApplicationStopping.IsCancellationRequested)
            {
                throw new InvalidOperationException("Ứng dụng đang dừng, không thể bắt đầu tác vụ.");
            }

            if (_current is { IsRunning: true })
            {
                throw new InvalidOperationException("Một tác vụ đang chạy. Hãy đợi hoặc hủy tác vụ đó.");
            }

            var job = new Job(request.Action, request.Story);
            _current = job;
            _execution = Task.Run(() => ExecuteAsync(job, command, request));
            return job.Snapshot();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? execution;
        lock (_gate)
        {
            if (_current is { IsRunning: true }) _current.Cancel();
            execution = _execution;
        }

        if (execution is not null) await execution.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public bool Cancel(Guid id)
    {
        lock (_gate)
        {
            if (_current?.Id != id || !_current.IsRunning)
            {
                return false;
            }

            _current.Cancel();
            return true;
        }
    }

    private async Task ExecuteAsync(Job job, ParsedCommand command, JobRequest request)
    {
        using var stopping = lifetime.ApplicationStopping.Register(job.Cancel);
        using var writer = new JobWriter(job);
        var output = new ConsoleOutput(writer, interactive: false);
        var exitCode = ExitCodes.Failed;
        string? videoPath = null;
        try
        {
            job.Token.ThrowIfCancellationRequested();
            exitCode = await StudioCommandRunner.ExecuteAsync(command, output, job.Token).ConfigureAwait(false);

            if (exitCode == ExitCodes.Ok && request.Action is "render" or "produce")
            {
                videoPath = StudioCommandRunner.GetVideoPath(command);
            }
        }
        catch (OperationCanceledException)
        {
            output.Warning("Đã hủy.");
            exitCode = ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Tác vụ {Action} thất bại", request.Action);
            output.Error("Tác vụ thất bại: " + ex.Message);
            if (ex is RenderException { WorkDirectory: { } work } && Directory.Exists(work))
            {
                output.Line("Thư mục làm việc được giữ lại để kiểm tra: " + work);
            }
            exitCode = ExitCodes.Failed;
        }
        finally
        {
            output.EndStatus();
            job.Complete(exitCode, videoPath);
        }
    }
}

internal sealed class JobLifetimeService(JobManager jobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => jobs.StopAsync(cancellationToken);
}

internal sealed class Job
{
    private const int MaxLogLength = 256_000;
    private readonly Lock _gate = new();
    private readonly StringBuilder _log = new();
    private readonly CancellationTokenSource _cancellation = new();
    private int? _exitCode;
    private string? _videoPath;
    private bool _truncated;

    public Job(string action, string? story) => (Action, Story) = (action, story);
    public Guid Id { get; } = Guid.NewGuid();
    public string Action { get; }
    public string? Story { get; }
    public CancellationToken Token => _cancellation.Token;
    public bool IsRunning { get { lock (_gate) return _exitCode is null; } }
    public string? VideoPath { get { lock (_gate) return _videoPath; } }

    public void Cancel() => _cancellation.Cancel();

    public void Append(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (_gate)
        {
            _log.Append(text);
            if (_log.Length > MaxLogLength)
            {
                _log.Remove(0, _log.Length - MaxLogLength);
                _truncated = true;
            }
        }
    }

    public void Complete(int exitCode, string? videoPath)
    {
        lock (_gate)
        {
            _videoPath = exitCode == ExitCodes.Ok ? videoPath : null;
            _exitCode = exitCode;
        }
    }

    public JobSnapshot Snapshot()
    {
        lock (_gate)
        {
            var status = _exitCode switch { null => "running", 0 => "succeeded", 130 => "cancelled", _ => "failed" };
            return new JobSnapshot(Id, Action, Story, status,
                (_truncated ? "[Nhật ký cũ đã được cắt bớt]\n" : "") + _log, _exitCode, _videoPath is not null);
        }
    }
}

internal sealed class JobWriter(Job job) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;
    public override void Write(char value) => job.Append(value.ToString());
    public override void Write(string? value) => job.Append(value);
    public override void WriteLine() => job.Append(NewLine);
    public override void WriteLine(string? value) => job.Append(value + NewLine);
}
