using System.Runtime.InteropServices;
using Filmaker.Media;

namespace Filmaker.Speech;

public sealed class EdgeTtsNotFoundException(string message) : Exception(message);

public sealed class EdgeTtsException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>How to start edge-tts: the executable itself, or a Python interpreter with <c>-m edge_tts</c>.</summary>
public sealed record EdgeTtsCommand(string FileName, IReadOnlyList<string> PrefixArguments)
{
    public const string EnvironmentVariable = "FILMAKER_EDGE_TTS";

    private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    private static readonly string ExecutableName = IsWindows ? "edge-tts.exe" : "edge-tts";

    public string Display => PrefixArguments.Count == 0 ? FileName : $"{FileName} {string.Join(' ', PrefixArguments)}";

    /// <summary>
    /// Looks in <c>FILMAKER_EDGE_TTS</c>, PATH, the per-user Python script folders (pip does not add them to
    /// PATH) and finally <c>python -m edge_tts</c>. Each candidate must answer <c>--version</c>.
    /// </summary>
    public static async Task<EdgeTtsCommand> LocateAsync(CancellationToken cancellationToken)
    {
        foreach (var candidate in Candidates())
        {
            if (await WorksAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        throw new EdgeTtsNotFoundException(
            $"Không tìm thấy edge-tts. Cài Python rồi chạy 'python -m pip install edge-tts', hoặc đặt biến môi trường {EnvironmentVariable} trỏ tới edge-tts.exe.");
    }

    private static async Task<bool> WorksAsync(EdgeTtsCommand candidate, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var result = await ProcessRunner.RunAsync(candidate.FileName, [.. candidate.PrefixArguments, "--version"],
                null, null, timeout.Token).ConfigureAwait(false);
            return result.ExitCode == 0 && result.StandardOutput.Contains("edge-tts", StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static IEnumerable<EdgeTtsCommand> Candidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ExecutableCandidates())
        {
            string full;
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    continue;
                }

                full = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (seen.Add(full))
            {
                yield return new EdgeTtsCommand(full, []);
            }
        }

        foreach (var python in IsWindows ? new[] { "python.exe", "py.exe" } : ["python3", "python"])
        {
            foreach (var directory in PathDirectories())
            {
                string candidate;
                try
                {
                    candidate = Path.GetFullPath(Path.Combine(directory, python));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    continue;
                }

                // The Microsoft Store alias in WindowsApps is not an interpreter.
                if (File.Exists(candidate) && !candidate.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) && seen.Add(candidate))
                {
                    yield return new EdgeTtsCommand(candidate, ["-m", "edge_tts"]);
                }
            }
        }
    }

    private static IEnumerable<string> ExecutableCandidates()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariable)?.Trim().Trim('"');
        if (!string.IsNullOrEmpty(configured))
        {
            yield return configured;
            yield return Path.Combine(configured, ExecutableName);
        }

        foreach (var directory in PathDirectories())
        {
            yield return Path.Combine(directory, ExecutableName);
        }

        if (!IsWindows)
        {
            yield break;
        }

        foreach (var root in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python"),
                 })
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var version in Directory.EnumerateDirectories(root, "Python*").OrderByDescending(name => name, StringComparer.OrdinalIgnoreCase))
            {
                yield return Path.Combine(version, "Scripts", ExecutableName);
            }
        }
    }

    private static IEnumerable<string> PathDirectories()
    {
        var values = new List<string?> { Environment.GetEnvironmentVariable("PATH") };
        if (IsWindows)
        {
            // A fresh install is not visible in the PATH of already running processes.
            values.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
            values.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine));
        }

        return values
            .Where(value => !string.IsNullOrEmpty(value))
            .SelectMany(value => value!.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(directory => Environment.ExpandEnvironmentVariables(directory.Trim('"')))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }
}
