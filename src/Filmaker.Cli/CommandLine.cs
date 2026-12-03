namespace Filmaker.Cli;

internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int Cancelled = 130;
}

internal sealed class UsageException(string message) : Exception(message);

/// <param name="Options">Option name → whether it takes a value.</param>
internal sealed record CommandSpec(
    string Name,
    string Arguments,
    string Summary,
    int MinPositionals,
    int MaxPositionals,
    IReadOnlyDictionary<string, bool> Options,
    string Details);

internal sealed class ParsedCommand(CommandSpec spec)
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);

    public CommandSpec Spec { get; } = spec;

    public List<string> Positionals { get; } = [];

    public bool HelpRequested { get; set; }

    public bool Has(string option) => _options.ContainsKey(option);

    public string? Value(string option) => _options.GetValueOrDefault(option);

    public int? IntValue(string option, int min, int max)
    {
        var text = Value(option);
        if (text is null)
        {
            return null;
        }

        return int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new UsageException($"{option} phải là số nguyên từ {min} đến {max} (nhận '{text}').");
    }

    internal void Set(string option, string? value)
    {
        if (!_options.TryAdd(option, value))
        {
            throw new UsageException($"Tham số {option} bị lặp lại.");
        }
    }
}

internal static class CommandLine
{
    private static readonly Dictionary<string, bool> BuildOptions = new() { ["--placeholders"] = false, ["--compose"] = false, ["--music"] = true };
    private static readonly Dictionary<string, bool> RenderOptions = new() { ["--out"] = true, ["--keep-work"] = false, ["--preset"] = true, ["--crf"] = true };

    private const string BuildDetails = """
          --placeholders     Scene chưa có ảnh/clip sẽ dùng thẻ storyboard tự vẽ (assets/placeholders/)
          --compose          Ghép scene chưa có ảnh/clip từ nhân vật và bối cảnh của studio
          --music <file>     Nhạc nền thay cho musicId của story
        """;

    private const string RenderDetails = """
          --out <file.mp4>   File xuất (mặc định: <thư mục timeline>/output/<id>.mp4)
          --keep-work        Giữ thư mục làm việc (.work-<id>: filtergraph, captions.ass, mix.wav)
          --preset <tên>     Preset x264: ultrafast … veryslow (mặc định medium)
          --crf <0-51>       Chất lượng x264, càng nhỏ càng nét (mặc định 18)

        Phụ đề của timeline được ghi thêm thành file .srt cạnh MP4.
        """;

    public static readonly IReadOnlyList<CommandSpec> Commands =
    [
        new("validate", "<file|thư-mục>...", "Kiểm tra brand/character/story/timeline (mặc định: thư mục hiện tại)", 0, int.MaxValue,
            new Dictionary<string, bool> { ["--no-file-check"] = false },
            """
              --no-file-check    Bỏ qua kiểm tra file tham chiếu (font, SFX, ảnh, asset của timeline)

            Ví dụ:
              filmaker validate studio
              filmaker validate studio/examples/luong-di-dau-mat-roi/story.json
            """),
        new("prompts", "<story.json>", "Tạo prompt vẽ ảnh và kịch bản thu giọng (prompts.md, prompts.json)", 1, 1,
            new Dictionary<string, bool>(),
            """
            Ghi prompts.md (đọc/copy) và prompts.json (cho công cụ khác) cạnh story.json.
            Mỗi scene có tên file ảnh cần đặt vào assets/images/ và tên file giọng cho assets/voice/.
            """),
        new("voice", "<story.json>", "Tạo giọng đọc MP3 và phụ đề SRT cho từng câu thoại bằng edge-tts", 1, 1,
            new Dictionary<string, bool> { ["--overwrite"] = false },
            """
              --overwrite        Tạo lại cả những câu đã có giọng do edge-tts tạo và vẫn khớp kịch bản

            Ghi assets/voice/<scene>-<n>.mp3 và .srt cạnh story.json. Giọng lấy từ story.voice
            (speakers, rồi default); nếu thiếu thì dùng giọng mặc định theo ngôn ngữ của story.
            Với edge-tts ≥ 7 chạy bằng Python, ghi thêm <scene>-<n>.words.json (mốc thời gian từng từ) để phụ đề
            bám theo lời đọc và tô màu karaoke; câu cũ chưa có file này cũng được tạo lại.
            Câu đã sửa lời, đổi giọng hoặc tốc độ được tạo lại; file giọng tự thu không bao giờ bị ghi đè.
            Cần Python và 'python -m pip install edge-tts' (hoặc biến môi trường FILMAKER_EDGE_TTS).
            Lời thoại được gửi tới dịch vụ giọng nói trực tuyến của Microsoft, nên cần kết nối mạng.
            """),
        new("build-timeline", "<story.json>", "Ghép story + asset thành timeline.json (chưa render)", 1, 1,
            BuildOptions,
            BuildDetails + """

            Asset được tìm theo quy ước (cạnh story.json):
              assets/clips/<scene>.mp4|mov|webm|mkv   (ưu tiên)
              assets/images/<scene>.png|jpg|jpeg|webp
              assets/voice/<scene>-<n>.wav|mp3|m4a|…   (n = thứ tự dòng thoại, từ 1)
            Thiếu file giọng: thời lượng được ước tính từ số chữ (cảnh báo BUILD_VOICE_MISSING).
            """),
        new("render", "<timeline.json>", "Dựng MP4 H.264/AAC từ timeline bằng FFmpeg", 1, 1,
            RenderOptions, RenderDetails),
        new("produce", "<story.json>", "build-timeline rồi render trong một bước", 1, 1,
            BuildOptions.Concat(RenderOptions).ToDictionary(),
            BuildDetails + RenderDetails + """

            Ví dụ:
              filmaker produce studio/examples/luong-di-dau-mat-roi/story.json --placeholders
            """),
    ];

    public static CommandSpec? Find(string name) => Commands.FirstOrDefault(c => c.Name == name);

    public static ParsedCommand Parse(CommandSpec spec, IReadOnlyList<string> arguments)
    {
        var parsed = new ParsedCommand(spec);
        var optionsEnded = false;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];

            // Before the positional rule: "/?" does not start with '-'.
            if (!optionsEnded && argument is "-h" or "--help" or "/?")
            {
                parsed.HelpRequested = true;
                continue;
            }

            if (optionsEnded || !argument.StartsWith('-') || argument == "-")
            {
                parsed.Positionals.Add(argument);
                continue;
            }

            if (argument == "--")
            {
                optionsEnded = true;
                continue;
            }

            var name = argument;
            string? inlineValue = null;
            var equals = argument.IndexOf('=');
            if (equals > 0)
            {
                name = argument[..equals];
                inlineValue = argument[(equals + 1)..];
            }

            if (!spec.Options.TryGetValue(name, out var takesValue))
            {
                throw new UsageException($"Lệnh '{spec.Name}' không có tham số {name}.");
            }

            if (!takesValue)
            {
                if (inlineValue is not null)
                {
                    throw new UsageException($"Tham số {name} không nhận giá trị.");
                }

                parsed.Set(name, null);
            }
            else if (inlineValue is not null)
            {
                parsed.Set(name, inlineValue);
            }
            else if (i + 1 < arguments.Count)
            {
                parsed.Set(name, arguments[++i]);
            }
            else
            {
                throw new UsageException($"Tham số {name} cần một giá trị.");
            }
        }

        if (!parsed.HelpRequested)
        {
            if (parsed.Positionals.Count < spec.MinPositionals)
            {
                throw new UsageException($"Thiếu {spec.Arguments}. Cách dùng: filmaker {spec.Name} {spec.Arguments}");
            }

            if (parsed.Positionals.Count > spec.MaxPositionals)
            {
                throw new UsageException($"Thừa tham số: {string.Join(' ', parsed.Positionals.Skip(spec.MaxPositionals))}");
            }
        }

        return parsed;
    }

    public static string GeneralHelp()
    {
        var lines = new List<string>
        {
            "filmaker — dựng video hoạt hình dọc 9:16 (story → timeline → MP4)",
            "",
            "Cách dùng: filmaker <lệnh> [tham số]",
            "",
            "Lệnh:",
        };
        lines.AddRange(Commands.Select(c => $"  {$"{c.Name} {c.Arguments}",-36} {c.Summary}"));
        lines.Add($"  {"help [lệnh]",-36} Hướng dẫn chi tiết của một lệnh");
        lines.Add("");
        lines.Add("Quy trình: viết story.json → filmaker prompts → đặt ảnh vào assets/ → filmaker voice → filmaker produce");
        lines.Add("FFmpeg: tự tìm trong PATH và thư mục cài của winget; hoặc đặt biến môi trường FILMAKER_FFMPEG.");
        lines.Add("edge-tts: python -m pip install edge-tts; hoặc đặt biến môi trường FILMAKER_EDGE_TTS.");
        lines.Add("Mã thoát: 0 thành công · 1 có lỗi · 2 sai cú pháp · 130 bị hủy");
        return string.Join(Environment.NewLine, lines);
    }

    public static string CommandHelp(CommandSpec spec) =>
        $"filmaker {spec.Name} {spec.Arguments}{Environment.NewLine}{spec.Summary}{Environment.NewLine}{Environment.NewLine}"
        + spec.Details.ReplaceLineEndings(Environment.NewLine).TrimEnd();
}
