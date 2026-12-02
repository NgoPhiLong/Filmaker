using LongAnimation.Cli;
using LongAnimation.Media;

namespace LongAnimation.Tests.Cli;

public sealed class RenderProgressPrinterTests
{
    [Fact]
    public void Report_Redirected_LogsStagesAndFirstUpdateOfEachQuarter()
    {
        using var writer = new StringWriter();
        var printer = new RenderProgressPrinter(new ConsoleOutput(writer, interactive: false));

        printer.Report(new RenderProgress(RenderStage.Prepare));
        printer.Report(new RenderProgress(RenderStage.AudioMix));
        // ffmpeg updates never land on 25/50/75 exactly, and a fast render can skip a whole quarter (50–74%).
        foreach (var fraction in new[] { 0, 0.018, 0.231, 0.271, 0.289, 0.764, 0.985, 1 })
        {
            printer.Report(new RenderProgress(RenderStage.Video, fraction));
        }

        printer.Report(new RenderProgress(RenderStage.Verify));

        string[] expected =
        [
            "  Chuẩn bị…",
            "  Trộn âm thanh…",
            "  Dựng video…",
            "  Dựng video 0%",
            "  Dựng video 27%",
            "  Dựng video 76%",
            "  Dựng video 100%",
            "  Kiểm tra file xuất…",
        ];
        Assert.Equal(string.Concat(expected.Select(line => line + writer.NewLine)), writer.ToString());
    }

    [Fact]
    public void Report_Interactive_RedrawsOneBarAndClosesItBeforeNextStage()
    {
        using var writer = new StringWriter();
        var printer = new RenderProgressPrinter(new ConsoleOutput(writer, interactive: true));

        printer.Report(new RenderProgress(RenderStage.Loudness));
        foreach (var fraction in new[] { 0, 0.5, 0.504, 1 })
        {
            printer.Report(new RenderProgress(RenderStage.Video, fraction));
        }

        printer.Report(new RenderProgress(RenderStage.Verify));

        var nl = writer.NewLine;
        Assert.Equal(
            "  Đo độ to (EBU R128)…" + nl
            + Bar("  Dựng video [.........................]   0%")
            + Bar("  Dựng video [############.............]  50%")
            + Bar("  Dựng video [#########################] 100%")
            + nl + "  Kiểm tra file xuất…" + nl,
            writer.ToString());
    }

    private static string Bar(string text) => "\r" + text.PadRight(64);
}
