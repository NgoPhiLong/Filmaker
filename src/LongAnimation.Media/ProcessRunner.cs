using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LongAnimation.Media;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    /// <summary>Last non-empty lines of stderr, for error messages.</summary>
    public string ErrorTail(int lines = 12) =>
        string.Join(Environment.NewLine, StandardError
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(lines));
}

public static class ProcessRunner
{
    /// <summary>
    /// Children share the parent's console when there is one (even a windowless one): <c>CreateNoWindow</c> makes
    /// Windows start a new hidden conhost per process, which costs ~1.5 s per ffmpeg/ffprobe call on machines with
    /// endpoint protection. Without a console (GUI or service host) the hidden console avoids flashing windows.
    /// </summary>
    private static readonly Lazy<bool> NeedsHiddenConsole = new(() => OperatingSystem.IsWindows() && GetConsoleProcessList(new uint[1], 1) == 0);

    /// <summary>
    /// Runs a process without a shell (arguments are passed verbatim, so paths with spaces or Vietnamese
    /// characters need no quoting). Cancellation kills the whole process tree.
    /// </summary>
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? workingDirectory,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = NeedsHiddenConsole.Value,
            RedirectStandardInput = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (workingDirectory is not null)
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var gate = new Lock();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (gate)
            {
                stdout.AppendLine(e.Data);
            }

            onOutputLine?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (gate)
            {
                stderr.AppendLine(e.Data);
            }
        };

        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Không chạy được '{fileName}': {ex.Message}", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        // Flushes the asynchronous output handlers.
        process.WaitForExit();

        // A shared console also delivers Ctrl+C to the child, which may exit before the token is observed.
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
        }
    }

    /// <summary>Number of processes attached to the current console; 0 when there is no console.</summary>
    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList([Out] uint[] processList, uint processCount);
}
