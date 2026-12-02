using LongAnimation.Core.Validation;
using LongAnimation.Media;

namespace LongAnimation.Cli;

/// <summary>Console output with optional colours (disabled when redirected or <c>NO_COLOR</c> is set).</summary>
internal sealed class ConsoleOutput
{
    private readonly Lock _gate = new();
    private readonly TextWriter? _writer;
    private readonly bool _color;
    private bool _lineOpen;

    public ConsoleOutput()
    {
        Interactive = !Console.IsOutputRedirected;
        _color = Interactive && Environment.GetEnvironmentVariable("NO_COLOR") is null;
    }

    /// <summary>Uncoloured output to a supplied writer.</summary>
    internal ConsoleOutput(TextWriter writer, bool interactive)
    {
        _writer = writer;
        Interactive = interactive;
    }

    public bool Interactive { get; }

    private TextWriter Out => _writer ?? Console.Out;

    public void Line(string text = "") => Write(text, null, newLine: true);

    public void Info(string text) => Write(text, ConsoleColor.Cyan, newLine: true);

    public void Success(string text) => Write(text, ConsoleColor.Green, newLine: true);

    public void Warning(string text) => Write(text, ConsoleColor.Yellow, newLine: true);

    public void Error(string text) => Write(text, ConsoleColor.Red, newLine: true);

    /// <summary>Rewrites the current line (progress bars); falls back to plain lines when redirected.</summary>
    public void Status(string text)
    {
        lock (_gate)
        {
            Out.Write("\r" + text.PadRight(64));
            _lineOpen = true;
        }
    }

    public void EndStatus()
    {
        lock (_gate)
        {
            if (_lineOpen)
            {
                Out.WriteLine();
                _lineOpen = false;
            }
        }
    }

    public void Issues(ValidationReport report)
    {
        foreach (var group in report.Issues.GroupBy(i => i.File))
        {
            Write(group.Key is null ? "(chung)" : RelativePath(group.Key), ConsoleColor.White, newLine: true);
            foreach (var issue in group)
            {
                var error = issue.Severity == Severity.Error;
                Write(error ? "  lỗi      " : "  cảnh báo ", error ? ConsoleColor.Red : ConsoleColor.Yellow, newLine: false);
                Write(issue.Code, ConsoleColor.DarkGray, newLine: false);
                var location = string.IsNullOrEmpty(issue.Path) ? "" : $" {issue.Path}";
                Write($"{location}  {issue.Message}", null, newLine: true);
            }
        }
    }

    public void Summary(ValidationReport report, string subject)
    {
        var text = $"{subject}: {report.ErrorCount} lỗi, {report.WarningCount} cảnh báo.";
        if (report.HasErrors)
        {
            Error(text);
        }
        else if (report.WarningCount > 0)
        {
            Warning(text);
        }
        else
        {
            Success(text);
        }
    }

    public static string RelativePath(string path)
    {
        var full = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, full);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? full : relative;
    }

    private void Write(string text, ConsoleColor? color, bool newLine)
    {
        lock (_gate)
        {
            if (_lineOpen)
            {
                Out.WriteLine();
                _lineOpen = false;
            }

            if (color is { } value && _color)
            {
                Console.ForegroundColor = value;
            }

            if (newLine)
            {
                Out.WriteLine(text);
            }
            else
            {
                Out.Write(text);
            }

            if (color is not null && _color)
            {
                Console.ResetColor();
            }
        }
    }
}

/// <summary>Synchronous progress sink (ffmpeg output arrives on thread-pool threads).</summary>
internal sealed class RenderProgressPrinter(ConsoleOutput output) : IProgress<RenderProgress>
{
    private readonly Lock _gate = new();
    private RenderStage? _stage;
    private int _percent = -1;
    private int _quarter = -1;

    public void Report(RenderProgress value)
    {
        lock (_gate)
        {
            if (value.Stage != _stage)
            {
                output.EndStatus();
                _stage = value.Stage;
                _percent = -1;
                _quarter = -1;
                if (value.Stage != RenderStage.Video || !output.Interactive)
                {
                    output.Line($"  {Label(value.Stage)}…");
                }
            }

            if (value.Stage != RenderStage.Video || value.Fraction is not { } fraction)
            {
                return;
            }

            var percent = (int)Math.Floor(fraction * 100);
            if (percent == _percent)
            {
                return;
            }

            _percent = percent;
            if (output.Interactive)
            {
                var filled = percent / 4;
                output.Status($"  {Label(RenderStage.Video)} [{new string('#', filled)}{new string('.', 25 - filled)}] {percent,3}%");
            }
            else if (percent / 25 > _quarter)
            {
                // ffmpeg reports every ~0.5 s, so percentages skip values: log the first update of each quarter.
                _quarter = percent / 25;
                output.Line($"  {Label(RenderStage.Video)} {percent}%");
            }
        }
    }

    private static string Label(RenderStage stage) => stage switch
    {
        RenderStage.Prepare => "Chuẩn bị",
        RenderStage.AudioMix => "Trộn âm thanh",
        RenderStage.Loudness => "Đo độ to (EBU R128)",
        RenderStage.Video => "Dựng video",
        RenderStage.Verify => "Kiểm tra file xuất",
        _ => stage.ToString(),
    };
}
