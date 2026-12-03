using System.Text;
using Filmaker.Cli;
using Filmaker.Media;
using Filmaker.Speech;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
var output = new ConsoleOutput();
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    if (!cancellation.IsCancellationRequested)
    {
        e.Cancel = true;
        cancellation.Cancel();
    }
};

if (args.Length == 0)
{
    output.Line(CommandLine.GeneralHelp());
    return ExitCodes.Usage;
}

if (args[0] is "help" or "-h" or "--help" or "/?")
{
    var topic = args.Length > 1 ? CommandLine.Find(args[1]) : null;
    if (args.Length > 1 && topic is null)
    {
        output.Error($"Không có lệnh '{args[1]}'.");
        output.Line(CommandLine.GeneralHelp());
        return ExitCodes.Usage;
    }

    output.Line(topic is null ? CommandLine.GeneralHelp() : CommandLine.CommandHelp(topic));
    return ExitCodes.Ok;
}

var spec = CommandLine.Find(args[0]);
if (spec is null)
{
    output.Error($"Lệnh không hợp lệ: '{args[0]}'. Xem: filmaker help");
    return ExitCodes.Usage;
}

var commands = new Commands(output);
try
{
    var command = CommandLine.Parse(spec, args[1..]);
    if (command.HelpRequested)
    {
        output.Line(CommandLine.CommandHelp(spec));
        return ExitCodes.Ok;
    }

    return spec.Name switch
    {
        "validate" => commands.Validate(command),
        "prompts" => commands.Prompts(command),
        "voice" => await commands.VoiceAsync(command, cancellation.Token),
        "build-timeline" => await commands.BuildTimelineAsync(command, cancellation.Token),
        "render" => await commands.RenderAsync(command, cancellation.Token),
        "produce" => await commands.ProduceAsync(command, cancellation.Token),
        _ => throw new UsageException($"Lệnh chưa hỗ trợ: {spec.Name}"),
    };
}
catch (UsageException ex)
{
    output.Error(ex.Message);
    output.Line($"Xem: filmaker help {spec.Name}");
    return ExitCodes.Usage;
}
catch (OperationCanceledException)
{
    output.EndStatus();
    output.Warning("Đã hủy.");
    return ExitCodes.Cancelled;
}
catch (Exception ex) when (ex is FfmpegNotFoundException or EdgeTtsNotFoundException)
{
    output.Error(ex.Message);
    return ExitCodes.Failed;
}
catch (RenderException ex)
{
    output.EndStatus();
    output.Error($"Render thất bại: {ex.Message}");
    if (ex.WorkDirectory is not null && Directory.Exists(ex.WorkDirectory))
    {
        output.Line($"Thư mục làm việc được giữ lại để kiểm tra: {ConsoleOutput.RelativePath(ex.WorkDirectory)}");
    }

    return ExitCodes.Failed;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    output.EndStatus();
    output.Error($"Lỗi file: {ex.Message}");
    return ExitCodes.Failed;
}