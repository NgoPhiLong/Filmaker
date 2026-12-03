using Filmaker.Core.Scripts;
using Filmaker.Core.Text;

namespace Filmaker.Tests.Core;

public sealed class CaptionAlignerTests
{
    private static readonly SpokenWord[] Spoken =
    [
        new("Hôm", 113, 313), new("qua", 313, 688), new("chín", 875, 1125), new("giờ", 1125, 1400),
        new("sáng", 1500, 1800), new("lương", 2000, 2300), new("về", 2300, 2588),
    ];

    private static readonly string[] Chunks = ["Hôm qua,\nchín giờ", "sáng, lương về."];

    [Fact]
    public void Align_WithoutWords_SharesTheVoiceByCharacters()
    {
        var aligned = CaptionAligner.Align(["aaaa", "bb", "cccc"], voiceMs: 1000, spanMs: 1300, spoken: null, textIsSpoken: true);

        Assert.Equal([(0, 400), (400, 600), (600, 1300)], aligned.Select(a => (a.StartMs, a.EndMs)));
        Assert.All(aligned, a => Assert.Null(a.Words));
    }

    [Fact]
    public void Align_WithMatchingWords_StartsEachChunkWhenItsFirstWordIsSpoken()
    {
        var aligned = CaptionAligner.Align(Chunks, voiceMs: 3000, spanMs: 3400, Spoken, textIsSpoken: true);

        Assert.Equal([(0, 1500), (1500, 3400)], aligned.Select(a => (a.StartMs, a.EndMs)));
        Assert.Equal(
            [new SpokenWord("Hôm", 113, 313), new SpokenWord("qua,", 313, 688), new SpokenWord("chín", 875, 1125), new SpokenWord("giờ", 1125, 1400)],
            aligned[0].Words!);
        Assert.Equal(
            [new SpokenWord("sáng,", 1500, 1800), new SpokenWord("lương", 2000, 2300), new SpokenWord("về.", 2300, 2588)],
            aligned[1].Words!);
    }

    [Fact]
    public void Align_IgnoresCaseAndPunctuationButNotDiacritics()
    {
        var upper = CaptionAligner.Align(["HÔM QUA… CHÍN GIỜ", "SÁNG – LƯƠNG VỀ!"], 3000, 3400, Spoken, textIsSpoken: true);
        Assert.Equal(1500, upper[1].StartMs);
        Assert.Equal(new SpokenWord("–", 1800, 1800), upper[1].Words![1]);

        var withoutDiacritics = CaptionAligner.Align(["Hom qua chin gio", "sang luong ve"], 3000, 3400, Spoken, textIsSpoken: true);
        Assert.All(withoutDiacritics, a => Assert.Null(a.Words));
    }

    [Fact]
    public void Align_CaptionWrittenDifferently_OnlySkipsTheSilenceAroundTheSpeech()
    {
        var aligned = CaptionAligner.Align(["aaaa", "bbbb"], voiceMs: 3000, spanMs: 3400, Spoken, textIsSpoken: false);

        // Shared by characters between the first word (113 ms) and the end of the last one (2588 ms).
        Assert.Equal([(0, 1351), (1351, 3400)], aligned.Select(a => (a.StartMs, a.EndMs)));
        Assert.All(aligned, a => Assert.Null(a.Words));
    }

    [Fact]
    public void Align_KeepsChunksOnScreenForAMinimumTime()
    {
        SpokenWord[] spoken = [new("Một", 0, 100), new("hai", 120, 200), new("ba", 220, 2000)];

        var aligned = CaptionAligner.Align(["Một", "hai", "ba"], voiceMs: 2000, spanMs: 2400, spoken, textIsSpoken: true);

        Assert.Equal([(0, 500), (500, 1000), (1000, 2400)], aligned.Select(a => (a.StartMs, a.EndMs)));
        Assert.Equal(new SpokenWord("hai", 500, 500), aligned[1].Words![0]);

        var tiny = CaptionAligner.Align(["Một", "hai", "ba"], voiceMs: 200, spanMs: 300, spoken, textIsSpoken: true);
        Assert.Equal([(0, 100), (100, 200), (200, 300)], tiny.Select(a => (a.StartMs, a.EndMs)));
    }

    [Fact]
    public void Align_ChunkBoundaryInsideASpokenWord_IsInterpolated()
    {
        var aligned = CaptionAligner.Align(["AB", "CD"], voiceMs: 2000, spanMs: 4000, [new SpokenWord("abcd", 0, 2000)], textIsSpoken: true);

        Assert.Equal([(0, 1000), (1000, 4000)], aligned.Select(a => (a.StartMs, a.EndMs)));
        Assert.Equal([new SpokenWord("AB", 0, 1000)], aligned[0].Words!);
        Assert.Equal([new SpokenWord("CD", 1000, 2000)], aligned[1].Words!);
    }
}
