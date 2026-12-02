using LongAnimation.Cli;

namespace LongAnimation.Tests.Cli;

public sealed class CommandLineTests
{
    [Fact]
    public void Commands_AreListedInWorkflowOrder()
    {
        Assert.Equal(new[] { "validate", "prompts", "build-timeline", "render", "produce" }, CommandLine.Commands.Select(c => c.Name));
    }

    [Theory]
    [InlineData("validate")]
    [InlineData("prompts")]
    [InlineData("build-timeline")]
    [InlineData("render")]
    [InlineData("produce")]
    public void Find_KnownCommand_ReturnsSpec(string name)
    {
        Assert.Equal(name, CommandLine.Find(name)?.Name);
    }

    [Theory]
    [InlineData("Validate")]
    [InlineData("help")]
    [InlineData("build")]
    [InlineData("")]
    public void Find_UnknownNameOrOtherCase_ReturnsNull(string name)
    {
        Assert.Null(CommandLine.Find(name));
    }

    [Fact]
    public void Parse_PositionalsAndFlags_AreSeparated()
    {
        var parsed = Parse("validate", "studio", "--no-file-check", "other.json");

        Assert.Equal(new[] { "studio", "other.json" }, parsed.Positionals);
        Assert.True(parsed.Has("--no-file-check"));
        Assert.Null(parsed.Value("--no-file-check"));
        Assert.False(parsed.HelpRequested);
    }

    [Fact]
    public void Parse_ValidateWithoutArguments_IsAccepted()
    {
        var parsed = Parse("validate");

        Assert.Empty(parsed.Positionals);
        Assert.False(parsed.Has("--no-file-check"));
    }

    [Fact]
    public void Parse_DoubleDash_TreatsTheRestAsPositionals()
    {
        var parsed = Parse("validate", "--", "--no-file-check", "-h", "/?");

        Assert.Equal(new[] { "--no-file-check", "-h", "/?" }, parsed.Positionals);
        Assert.False(parsed.Has("--no-file-check"));
        Assert.False(parsed.HelpRequested);
    }

    [Fact]
    public void Parse_SingleDash_IsPositional()
    {
        Assert.Equal(new[] { "-" }, Parse("render", "-").Positionals);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("/?")]
    public void Parse_HelpAlias_RequestsHelpWithoutPositionalCheck(string alias)
    {
        var parsed = Parse("render", alias);

        Assert.True(parsed.HelpRequested);
        Assert.Empty(parsed.Positionals);
    }

    [Fact]
    public void Parse_HelpAfterTooManyPositionals_SkipsCountCheck()
    {
        var parsed = Parse("render", "a.json", "b.json", "/?");

        Assert.True(parsed.HelpRequested);
        Assert.Equal(new[] { "a.json", "b.json" }, parsed.Positionals);
    }

    [Fact]
    public void Parse_UnknownOptionWithHelp_StillFails()
    {
        Assert.Equal("Lệnh 'render' không có tham số --bogus.", UsageError("render --help --bogus"));
    }

    [Fact]
    public void Parse_ValueOptions_AcceptSeparateAndInlineValues()
    {
        var parsed = Parse("render", "timeline.json", "--out", "video.mp4", "--preset=fast", "--crf=20", "--keep-work");

        Assert.Equal(new[] { "timeline.json" }, parsed.Positionals);
        Assert.Equal("video.mp4", parsed.Value("--out"));
        Assert.Equal("fast", parsed.Value("--preset"));
        Assert.Equal(20, parsed.IntValue("--crf", 0, 51));
        Assert.True(parsed.Has("--keep-work"));
    }

    [Fact]
    public void Parse_InlineValue_SplitsAtFirstEqualsSign()
    {
        Assert.Equal("a=b.mp4", Parse("render", "t.json", "--out=a=b.mp4").Value("--out"));
    }

    [Fact]
    public void Parse_EmptyInlineValue_IsKept()
    {
        var parsed = Parse("render", "t.json", "--out=");

        Assert.True(parsed.Has("--out"));
        Assert.Equal("", parsed.Value("--out"));
    }

    [Fact]
    public void Parse_ValueOption_TakesNextArgumentEvenIfItLooksLikeAnOption()
    {
        var parsed = Parse("render", "t.json", "--out", "--keep-work");

        Assert.Equal("--keep-work", parsed.Value("--out"));
        Assert.False(parsed.Has("--keep-work"));
    }

    [Fact]
    public void Parse_Produce_AcceptsBuildAndRenderOptions()
    {
        var parsed = Parse("produce", "story.json", "--placeholders", "--music", "nhạc vui.mp3", "--out", "v.mp4", "--keep-work", "--preset", "ultrafast", "--crf", "23");

        Assert.Equal(new[] { "story.json" }, parsed.Positionals);
        Assert.True(parsed.Has("--placeholders"));
        Assert.Equal("nhạc vui.mp3", parsed.Value("--music"));
        Assert.Equal("v.mp4", parsed.Value("--out"));
        Assert.True(parsed.Has("--keep-work"));
        Assert.Equal("ultrafast", parsed.Value("--preset"));
        Assert.Equal(23, parsed.IntValue("--crf", 0, 51));
    }

    [Theory]
    [InlineData("render t.json --bogus", "Lệnh 'render' không có tham số --bogus.")]
    [InlineData("render t.json -x", "Lệnh 'render' không có tham số -x.")]
    [InlineData("prompts story.json --placeholders", "Lệnh 'prompts' không có tham số --placeholders.")]
    [InlineData("render t.json --out", "Tham số --out cần một giá trị.")]
    [InlineData("validate --no-file-check=yes", "Tham số --no-file-check không nhận giá trị.")]
    [InlineData("render t.json --keep-work --keep-work", "Tham số --keep-work bị lặp lại.")]
    [InlineData("render t.json --out a.mp4 --out=b.mp4", "Tham số --out bị lặp lại.")]
    [InlineData("render", "Thiếu <timeline.json>. Cách dùng: longanim render <timeline.json>")]
    [InlineData("build-timeline a.json b.json", "Thừa tham số: b.json")]
    [InlineData("prompts a.json b.json c.json", "Thừa tham số: b.json c.json")]
    public void Parse_InvalidArguments_ThrowsUsageException(string commandLine, string expected)
    {
        Assert.Equal(expected, UsageError(commandLine));
    }

    [Fact]
    public void IntValue_AbsentOption_ReturnsNull()
    {
        Assert.Null(Parse("render", "t.json").IntValue("--crf", 0, 51));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("51", 51)]
    [InlineData("+7", 7)]
    public void IntValue_InRange_ReturnsValue(string text, int expected)
    {
        Assert.Equal(expected, Parse("render", "t.json", "--crf", text).IntValue("--crf", 0, 51));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("52")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("1e2")]
    [InlineData("")]
    public void IntValue_InvalidOrOutOfRange_ThrowsUsageException(string text)
    {
        var parsed = Parse("render", "t.json", "--crf", text);

        var exception = Assert.Throws<UsageException>(() => parsed.IntValue("--crf", 0, 51));
        Assert.Equal($"--crf phải là số nguyên từ 0 đến 51 (nhận '{text}').", exception.Message);
    }

    [Fact]
    public void GeneralHelp_ListsEveryCommandAndExitCodes()
    {
        var help = CommandLine.GeneralHelp();

        Assert.All(CommandLine.Commands, command => Assert.Contains($"  {command.Name} {command.Arguments}", help));
        Assert.Contains("help [lệnh]", help);
        Assert.Contains("Mã thoát: 0 thành công · 1 có lỗi · 2 sai cú pháp · 130 bị hủy", help);
    }

    [Theory]
    [InlineData("validate")]
    [InlineData("prompts")]
    [InlineData("build-timeline")]
    [InlineData("render")]
    [InlineData("produce")]
    public void CommandHelp_StartsWithUsageAndDocumentsEveryOption(string name)
    {
        var spec = CommandLine.Find(name)!;

        var help = CommandLine.CommandHelp(spec);

        Assert.StartsWith($"longanim {spec.Name} {spec.Arguments}{Environment.NewLine}{spec.Summary}{Environment.NewLine}", help);
        Assert.All(spec.Options.Keys, option => Assert.Contains(option, help));
        var withoutNewLines = help.Replace(Environment.NewLine, "\u2424");
        Assert.DoesNotContain("\r", withoutNewLines);
        Assert.DoesNotContain("\n", withoutNewLines);
        Assert.Equal(help.TrimEnd(), help);
    }

    private static ParsedCommand Parse(string command, params string[] arguments) =>
        CommandLine.Parse(CommandLine.Find(command) ?? throw new InvalidOperationException("Unknown command " + command), arguments);

    private static string UsageError(string commandLine)
    {
        var parts = commandLine.Split(' ');
        return Assert.Throws<UsageException>(() => Parse(parts[0], parts[1..])).Message;
    }
}
