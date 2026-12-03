using System.Text;
using System.Text.RegularExpressions;
using Filmaker.Media;

namespace Filmaker.Speech;

/// <param name="Rate">Relative speed such as <c>+10%</c>.</param>
/// <param name="Pitch">Relative pitch such as <c>-5Hz</c>.</param>
/// <param name="Volume">Relative volume such as <c>+0%</c>.</param>
public sealed record SpeechRequest(string Text, string Voice, string Rate = "+0%", string? Pitch = null, string? Volume = null);

public sealed record EdgeVoice(string Name, string Gender)
{
    public string Locale => string.Join('-', Name.Split('-').Take(2));
}

public interface ISpeechSynthesizer
{
    /// <summary>Writes an MP3 and, when <paramref name="subtitlePath"/> is given, the matching SRT.</summary>
    Task SynthesizeAsync(SpeechRequest request, string audioPath, string? subtitlePath, CancellationToken cancellationToken);
}

/// <summary>
/// Wrapper around the edge-tts command line tool. The text is sent to Microsoft's online speech service,
/// so an internet connection is required.
/// </summary>
public sealed partial class EdgeTtsClient(EdgeTtsCommand command) : ISpeechSynthesizer
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The free service drops connections now and then; a failed request is retried with a growing pause.</summary>
    public int Attempts { get; init; } = 5;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1.5);

    public async Task SynthesizeAsync(SpeechRequest request, string audioPath, string? subtitlePath, CancellationToken cancellationToken)
    {
        Validate(request);
        var work = Directory.CreateTempSubdirectory("filmaker-tts-").FullName;
        try
        {
            var textFile = Path.Combine(work, "text.txt");
            var audio = Path.Combine(work, "voice.mp3");
            var subtitles = Path.Combine(work, "voice.srt");
            await File.WriteAllTextAsync(textFile, request.Text, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            var arguments = new List<string>(command.PrefixArguments)
            {
                "--voice", request.Voice,
                $"--rate={request.Rate}",
                "--file", textFile,
                "--write-media", audio,
                "--write-subtitles", subtitles,
            };
            if (request.Pitch is not null) arguments.Add($"--pitch={request.Pitch}");
            if (request.Volume is not null) arguments.Add($"--volume={request.Volume}");

            await RunWithRetryAsync(arguments, audio, cancellationToken).ConfigureAwait(false);
            Publish(audio, audioPath);
            if (subtitlePath is not null)
            {
                if (!File.Exists(subtitles))
                {
                    await File.WriteAllTextAsync(subtitles, "", Utf8NoBom, cancellationToken).ConfigureAwait(false);
                }

                Publish(subtitles, subtitlePath);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leftover temp folder; nothing the caller can act on.
            }
        }
    }

    public async Task<IReadOnlyList<EdgeVoice>> ListVoicesAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync([.. command.PrefixArguments, "--list-voices"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new EdgeTtsException(Explain(result));
        }

        return ParseVoices(result.StandardOutput);
    }

    internal static IReadOnlyList<EdgeVoice> ParseVoices(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(columns => columns.Length >= 2 && VoiceName().IsMatch(columns[0]))
            .Select(columns => new EdgeVoice(columns[0], columns[1]))
            .ToArray();

    internal static void Validate(SpeechRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            throw new EdgeTtsException("Câu thoại trống nên không tạo được giọng.");
        }

        if (!VoiceName().IsMatch(request.Voice))
        {
            throw new EdgeTtsException($"Tên giọng không hợp lệ: '{request.Voice}' (ví dụ: vi-VN-HoaiMyNeural).");
        }

        if (!Percent().IsMatch(request.Rate))
        {
            throw new EdgeTtsException($"Tốc độ không hợp lệ: '{request.Rate}' (ví dụ: +10%).");
        }

        if (request.Volume is not null && !Percent().IsMatch(request.Volume))
        {
            throw new EdgeTtsException($"Âm lượng không hợp lệ: '{request.Volume}' (ví dụ: +0%).");
        }

        if (request.Pitch is not null && !Hertz().IsMatch(request.Pitch))
        {
            throw new EdgeTtsException($"Cao độ không hợp lệ: '{request.Pitch}' (ví dụ: -5Hz).");
        }
    }

    private async Task RunWithRetryAsync(IReadOnlyList<string> arguments, string audio, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            string failure;
            try
            {
                var result = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
                if (result.ExitCode == 0 && File.Exists(audio) && new FileInfo(audio).Length > 0)
                {
                    return;
                }

                failure = result.ExitCode == 0
                    ? "edge-tts không trả về âm thanh. Kiểm tra nội dung câu thoại và tên giọng."
                    : Explain(result);
            }
            catch (EdgeTtsException ex) when (attempt < Attempts && ex.InnerException is null)
            {
                failure = ex.Message;
            }

            if (attempt >= Attempts)
            {
                throw new EdgeTtsException(failure);
            }

            await Task.Delay(RetryDelay * Math.Pow(2, attempt - 1), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ProcessResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            return await ProcessRunner.RunAsync(command.FileName, arguments, null, null, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EdgeTtsException($"edge-tts không phản hồi sau {Timeout.TotalSeconds:0} giây. Kiểm tra kết nối mạng.");
        }
        catch (InvalidOperationException ex)
        {
            throw new EdgeTtsException(ex.Message, ex);
        }
    }

    private static string Explain(ProcessResult result)
    {
        var detail = result.ErrorTail(1);
        if (detail.Contains("No audio was received", StringComparison.OrdinalIgnoreCase))
        {
            return "edge-tts không nhận được âm thanh. Kiểm tra tên giọng, nội dung câu thoại và kết nối mạng.";
        }

        if (detail.Contains("ConnectionClosedBeforeAudio", StringComparison.OrdinalIgnoreCase))
        {
            return "Dịch vụ giọng nói đóng kết nối trước khi gửi âm thanh (lỗi tạm thời hoặc bị giới hạn tần suất). Hãy thử lại sau ít phút.";
        }

        if (detail.Length > 400)
        {
            detail = detail[..400] + "…";
        }

        return $"edge-tts thất bại (mã {result.ExitCode})." + (detail.Length == 0 ? "" : " " + detail);
    }

    private static void Publish(string source, string destination)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        Directory.CreateDirectory(directory);
        var staging = Path.Combine(directory, "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(source, staging);
            File.Move(staging, destination, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    [GeneratedRegex(@"^[a-z]{2,3}-[A-Z]{2}(?:-[A-Za-z0-9]+)+$", RegexOptions.CultureInvariant)]
    private static partial Regex VoiceName();

    [GeneratedRegex(@"^[+-]\d{1,3}%$", RegexOptions.CultureInvariant)]
    private static partial Regex Percent();

    [GeneratedRegex(@"^[+-]\d{1,3}Hz$", RegexOptions.CultureInvariant)]
    private static partial Regex Hertz();
}
