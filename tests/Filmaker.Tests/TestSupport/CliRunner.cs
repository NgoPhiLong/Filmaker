using Filmaker.Media;

namespace Filmaker.Tests.TestSupport;

/// <summary>Runs the real <c>filmaker</c> executable (copied next to the test assembly) as a child process.</summary>
public static class CliRunner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public static string ExecutablePath { get; } =
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "filmaker.exe" : "filmaker");

    public static async Task<ProcessResult> RunAsync(string workingDirectory, params string[] arguments)
    {
        Assert.True(File.Exists(ExecutablePath), "CLI executable not found: " + ExecutablePath);
        using var timeout = new CancellationTokenSource(Timeout);
        return await ProcessRunner.RunAsync(ExecutablePath, arguments, workingDirectory, null, timeout.Token);
    }

    /// <summary>Asserts the exit code and returns stdout; the failure message contains the whole output.</summary>
    public static string AssertExit(this ProcessResult result, int expected)
    {
        Assert.True(
            result.ExitCode == expected,
            $"Exit code {result.ExitCode}, expected {expected}.{Environment.NewLine}{result.StandardOutput}{result.StandardError}");
        return result.StandardOutput;
    }
}
