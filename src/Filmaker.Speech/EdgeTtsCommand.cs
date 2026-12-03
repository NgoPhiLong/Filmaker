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
    /// Python interpreter that imports an edge-tts package able to report word boundaries (edge-tts 7 or newer).
    /// <c>null</c> when only the command line tool is usable; captions are then timed by estimate.
    /// </summary>
    public string? WordsInterpreter { get; init; }

    /// <summary>This command plus <see cref="WordsInterpreter"/>, when a suitable interpreter can be found.</summary>
    public async Task<EdgeTtsCommand> WithWordsInterpreterAsync(CancellationToken cancellationToken)
    {
        var candidates = InterpreterCandidates(this, PathDirectories(),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate) && await ReportsWordsAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                return this with { WordsInterpreter = candidate };
            }
        }

        return this with { WordsInterpreter = null };
    }

    /// <summary>
    /// Interpreters that may hold the edge-tts package, most likely first: the one already running
    /// <c>-m edge_tts</c>; the virtual environment or Python installation the executable belongs to
    /// (including pipx and per-user pip installs); then any Python on PATH.
    /// </summary>
    internal static IReadOnlyList<string> InterpreterCandidates(
        EdgeTtsCommand command, IEnumerable<string> pathDirectories, string? userProfile, string? localAppData)
    {
        var names = IsWindows ? new[] { "python.exe" } : ["python3", "python"];
        var candidates = new List<string>();
        if (command.PrefixArguments.Contains("-m"))
        {
            candidates.Add(command.FileName);
        }
        else if (Path.GetDirectoryName(command.FileName) is { Length: > 0 } scripts)
        {
            // venv: Scripts\edge-tts.exe next to Scripts\python.exe; system install: Scripts\..\python.exe.
            candidates.AddRange(names.Select(name => Path.Combine(scripts, name)));
            if (Path.GetDirectoryName(scripts) is { Length: > 0 } install)
            {
                candidates.AddRange(names.Select(name => Path.Combine(install, name)));

                // pip --user: %APPDATA%\Python\Python312\Scripts belongs to %LOCALAPPDATA%\Programs\Python\Python312.
                var version = Path.GetFileName(install);
                if (IsWindows && !string.IsNullOrEmpty(localAppData) && version.StartsWith("Python", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(Path.Combine(localAppData, "Programs", "Python", version, "python.exe"));
                }
            }
        }

        if (!string.IsNullOrEmpty(userProfile))
        {
            var bin = IsWindows ? "Scripts" : "bin";
            foreach (var venvs in new[] { Path.Combine(userProfile, "pipx", "venvs"), Path.Combine(userProfile, ".local", "pipx", "venvs"), Path.Combine(userProfile, ".local", "share", "pipx", "venvs") })
            {
                candidates.AddRange(names.Select(name => Path.Combine(venvs, "edge-tts", bin, name)));
            }
        }

        foreach (var directory in pathDirectories)
        {
            candidates.AddRange(names.Select(name => Path.Combine(directory, name)));
        }

        return candidates
            .Select(TryGetFullPath)
            .OfType<string>()
            .Where(path => !path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            .Distinct(IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToArray();
    }

    private static async Task<bool> ReportsWordsAsync(string interpreter, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var result = await ProcessRunner.RunAsync(interpreter,
                ["-c", "import inspect, edge_tts; assert 'boundary' in inspect.signature(edge_tts.Communicate).parameters"],
                null, null, timeout.Token).ConfigureAwait(false);
            return result.ExitCode == 0;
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

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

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
