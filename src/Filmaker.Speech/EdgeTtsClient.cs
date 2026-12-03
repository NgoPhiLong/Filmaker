using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Filmaker.Core.Scripts;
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
    /// <summary>Whether <see cref="SynthesizeAsync"/> reports when each word is spoken.</summary>
    bool SupportsWordTimings { get; }

    /// <summary>Writes an MP3 and, when <paramref name="subtitlePath"/> is given, the matching SRT.</summary>
    Task<SpeechResult> SynthesizeAsync(SpeechRequest request, string audioPath, string? subtitlePath, CancellationToken cancellationToken);
}

/// <param name="Words">Spoken words with their time in the audio; <c>null</c> when the synthesizer cannot report them.</param>
public sealed record SpeechResult(IReadOnlyList<SpokenWord>? Words)
{
    public static SpeechResult WithoutWords { get; } = new((IReadOnlyList<SpokenWord>?)null);
}

/// <summary>
/// Wrapper around edge-tts. The text is sent to Microsoft's online speech service, so an internet connection
/// is required. When a Python interpreter with the edge-tts package is known
/// (<see cref="EdgeTtsCommand.WordsInterpreter"/>), a small embedded script asks the service for word timings,
/// which the command line tool cannot report.
/// </summary>
public sealed partial class EdgeTtsClient(EdgeTtsCommand command) : ISpeechSynthesizer
{
    internal const string WordsScriptResource = "Filmaker.Speech.edge_tts_words.py";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The free service drops connections now and then; a failed request is retried with a growing pause.</summary>
    public int Attempts { get; init; } = 5;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1.5);

    public bool SupportsWordTimings => command.WordsInterpreter is not null;

    public async Task<SpeechResult> SynthesizeAsync(SpeechRequest request, string audioPath, string? subtitlePath, CancellationToken cancellationToken)
    {
        Validate(request);
        var work = Directory.CreateTempSubdirectory("filmaker-tts-").FullName;
        try
        {
            var textFile = Path.Combine(work, "text.txt");
            var audio = Path.Combine(work, "voice.mp3");
            var subtitles = Path.Combine(work, "voice.srt");
            await File.WriteAllTextAsync(textFile, request.Text, Utf8NoBom, cancellationToken).ConfigureAwait(false);

            IReadOnlyList<SpokenWord>? words = null;
            if (command.WordsInterpreter is { } interpreter)
            {
                var script = Path.Combine(work, "edge_tts_words.py");
                var wordsFile = Path.Combine(work, "words.json");
                await WriteWordsScriptAsync(script, cancellationToken).ConfigureAwait(false);
                List<string> arguments = [script, "--voice", request.Voice, $"--rate={request.Rate}", "--file", textFile,
                    "--write-media", audio, "--write-words", wordsFile];
                AddOptionalArguments(arguments, request);
                await RunWithRetryAsync(interpreter, arguments, audio, cancellationToken).ConfigureAwait(false);
                words = ParseWords(await File.ReadAllTextAsync(wordsFile, cancellationToken).ConfigureAwait(false));
                var cues = words.Count == 0 ? [] : new[] { new SrtCue(words[0].StartMs, words[^1].EndMs, request.Text) };
                await File.WriteAllTextAsync(subtitles, SrtWriter.Write(cues), Utf8NoBom, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                List<string> arguments = [.. command.PrefixArguments, "--voice", request.Voice, $"--rate={request.Rate}",
                    "--file", textFile, "--write-media", audio, "--write-subtitles", subtitles];
                AddOptionalArguments(arguments, request);
                await RunWithRetryAsync(command.FileName, arguments, audio, cancellationToken).ConfigureAwait(false);
            }

            Publish(audio, audioPath);
            if (subtitlePath is not null)
            {
                if (!File.Exists(subtitles))
                {
                    await File.WriteAllTextAsync(subtitles, "", Utf8NoBom, cancellationToken).ConfigureAwait(false);
                }

                Publish(subtitles, subtitlePath);
            }

            return new SpeechResult(words);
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
        var result = await RunAsync(command.FileName, [.. command.PrefixArguments, "--list-voices"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new EdgeTtsException(Explain(result));
        }

        return ParseVoices(result.StandardOutput);
    }

    /// <summary>Reads the script output: times are in 100 ns units and become milliseconds in the audio.</summary>
    internal static IReadOnlyList<SpokenWord> ParseWords(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var words = new List<SpokenWord>();
            foreach (var item in document.RootElement.GetProperty("words").EnumerateArray())
            {
                var text = item.GetProperty("text").GetString()?.Trim();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                var offset = item.GetProperty("offset").GetInt64();
                var duration = Math.Max(0, item.GetProperty("duration").GetInt64());
                words.Add(new SpokenWord(text, Milliseconds(offset), Milliseconds(offset + duration)));
            }

            return [.. words.OrderBy(word => word.StartMs)];
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new EdgeTtsException("edge-tts trả về mốc thời gian từng từ không đọc được.", ex);
        }

        static int Milliseconds(long ticks) => (int)Math.Clamp((ticks + 5_000) / 10_000, 0, int.MaxValue);
    }

    private static void AddOptionalArguments(List<string> arguments, SpeechRequest request)
    {
        if (request.Pitch is not null) arguments.Add($"--pitch={request.Pitch}");
        if (request.Volume is not null) arguments.Add($"--volume={request.Volume}");
    }

    private static async Task WriteWordsScriptAsync(string path, CancellationToken cancellationToken)
    {
        await using var source = typeof(EdgeTtsClient).Assembly.GetManifestResourceStream(WordsScriptResource)
            ?? throw new InvalidOperationException($"Missing embedded resource {WordsScriptResource}.");
        await using var target = File.Create(path);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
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

    private async Task RunWithRetryAsync(string fileName, IReadOnlyList<string> arguments, string audio, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            string failure;
            try
            {
                var result = await RunAsync(fileName, arguments, cancellationToken).ConfigureAwait(false);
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

    private async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            return await ProcessRunner.RunAsync(fileName, arguments, null, null, timeout.Token).ConfigureAwait(false);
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
