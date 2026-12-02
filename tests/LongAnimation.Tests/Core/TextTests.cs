using LongAnimation.Core.Text;

namespace LongAnimation.Tests.Core;

public sealed class VietnameseTextTests
{
    [Fact]
    public void Clean_CollapsesWhitespaceAndTrims()
    {
        Assert.Equal("Ủa... lương mới về", VietnameseText.Clean("  Ủa...   lương\tmới\r\nvề  "));
    }

    [Fact]
    public void Clean_DecomposedInput_IsNormalisedToNfc()
    {
        Assert.Equal("v\u1EC1 nh\u00E0", VietnameseText.Clean("ve\u0302\u0300 nha\u0300"));
    }

    [Theory]
    [InlineData("Long", 4)]
    [InlineData("số dư", 5)]
    [InlineData("e\u0302\u0301", 1)]
    [InlineData("", 0)]
    public void VisibleLength_CountsGraphemes(string text, int expected)
    {
        Assert.Equal(expected, VietnameseText.VisibleLength(text));
    }

    [Theory]
    [InlineData("Ủa... lương mới về hôm qua mà?", 7)]
    [InlineData("Lương 30 triệu", 4)]
    [InlineData("Giảm 50k", 2)]
    [InlineData("... - !", 0)]
    [InlineData("", 0)]
    public void CountSyllables_CountsTokensAndDigits(string text, int expected)
    {
        Assert.Equal(expected, VietnameseText.CountSyllables(text));
    }

    [Theory]
    [InlineData("Ủa... lương mới về hôm qua mà?", 1.0, 1967)]
    [InlineData("Size lớn, full topping nha!", 1.0, 1340)]
    [InlineData("một hai ba bốn", 2.0, 476)]
    [InlineData("một hai ba bốn", 0.0, 9524)]
    [InlineData("", 1.0, 238)]
    public void EstimateSpeechMs_SyllablesSpeedAndInnerPauses(string text, double speed, int expected)
    {
        Assert.Equal(expected, VietnameseText.EstimateSpeechMs(text, 4.2, speed));
    }

    [Fact]
    public void EstimateSpeechMs_FinalPunctuation_AddsNoPause()
    {
        Assert.Equal(VietnameseText.EstimateSpeechMs("hết tiền rồi", 4.2, 1), VietnameseText.EstimateSpeechMs("hết tiền rồi...!", 4.2, 1));
    }

    [Theory]
    [InlineData("mà?", true)]
    [InlineData("nha!", true)]
    [InlineData("rồi.", true)]
    [InlineData("là...", true)]
    [InlineData("vậy…", true)]
    [InlineData("\"thật!\"", true)]
    [InlineData("(thật.)", true)]
    [InlineData("(đùa)", false)]
    [InlineData("lớn,", false)]
    [InlineData("lương", false)]
    public void EndsSentence_DetectsTerminalPunctuation(string word, bool expected)
    {
        Assert.Equal(expected, VietnameseText.EndsSentence(word));
    }

    [Theory]
    [InlineData("lớn,", true)]
    [InlineData("nói:", true)]
    [InlineData("vậy;", true)]
    [InlineData("-", true)]
    [InlineData("–", true)]
    [InlineData("—", true)]
    [InlineData("mà?", true)]
    [InlineData("\"ừ,\"", true)]
    [InlineData("lương", false)]
    [InlineData("tự-do", false)]
    public void EndsClause_DetectsPauses(string word, bool expected)
    {
        Assert.Equal(expected, VietnameseText.EndsClause(word));
    }
}

public sealed class CaptionSplitterTests
{
    [Theory]
    [InlineData("Và bây giờ, số dư còn lại là...", "Và bây giờ,\nsố dư còn lại là...")]
    [InlineData("Size lớn, full topping nha!", "Size lớn,\nfull topping nha!")]
    public void Split_StoryLines_BreakAfterPunctuation(string text, string expected)
    {
        Assert.Equal(new[] { expected }, CaptionSplitter.Split(text, 22, 2));
    }

    [Fact]
    public void Split_SeveralSentences_EndsChunksAtSentenceBoundaries()
    {
        var chunks = CaptionSplitter.Split("Lương về hôm qua. Hôm nay còn đúng năm mươi nghìn. Tháng này ăn mì gói.", 22, 2);

        Assert.Equal(new[] { "Lương về hôm qua.", "Hôm nay còn đúng\nnăm mươi nghìn.", "Tháng này ăn mì gói." }, chunks);
    }

    [Fact]
    public void Split_ShortText_IsOneLine()
    {
        Assert.Equal(new[] { "Xin chào" }, CaptionSplitter.Split("  Xin   chào ", 22, 2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t")]
    public void Split_EmptyText_ReturnsNoChunks(string text)
    {
        Assert.Empty(CaptionSplitter.Split(text, 22, 2));
    }

    [Fact]
    public void Split_WordLongerThanLine_IsKeptWhole()
    {
        Assert.Equal(new[] { "ừ", "Supercalifragilistic", "nha" }, CaptionSplitter.Split("ừ Supercalifragilistic nha", 10, 1));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(22, 0)]
    public void Split_InvalidLimits_Throw(int maxChars, int maxLines)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptionSplitter.Split("Xin chào", maxChars, maxLines));
    }

    [Theory]
    [InlineData(22, 2)]
    [InlineData(18, 2)]
    [InlineData(16, 1)]
    [InlineData(30, 3)]
    [InlineData(8, 2)]
    public void Split_LongParagraph_RespectsLimitsAndKeepsEveryWord(int maxChars, int maxLines)
    {
        const string text = "Tháng trước mình thề sẽ tiết kiệm, nhưng mà trà sữa giảm giá năm mươi phần trăm thì sao bỏ qua được? "
            + "Rồi tới cuối tuần, bạn rủ đi ăn lẩu, mình nghĩ: thôi thì sống cho hiện tại! Và bây giờ, số dư còn lại là... "
            + "ba mươi hai nghìn đồng.";

        var chunks = CaptionSplitter.Split(text, maxChars, maxLines);

        Assert.All(chunks, chunk =>
        {
            Assert.InRange(CaptionSplitter.LineCount(chunk), 1, maxLines);
            Assert.All(chunk.Split('\n'), line =>
            {
                Assert.False(string.IsNullOrWhiteSpace(line));
                Assert.True(VietnameseText.VisibleLength(line) <= maxChars || !line.Contains(' '), $"Line too long: '{line}'");
            });
        });
        Assert.Equal(VietnameseText.Clean(text), string.Join(' ', chunks.Select(c => c.Replace('\n', ' '))));
    }

    [Fact]
    public void Split_SameInput_IsDeterministic()
    {
        const string text = "Ủa... lương mới về hôm qua mà? Size lớn, full topping nha! Và bây giờ, số dư còn lại là...";

        Assert.Equal(CaptionSplitter.Split(text, 22, 2), CaptionSplitter.Split(text, 22, 2));
    }

    [Theory]
    [InlineData("Sale 50% toàn bộ cửa hàng", 18, "Sale 50% toàn\nbộ cửa hàng")]
    [InlineData("ab cd ef", 5, "ab\ncd ef")]
    [InlineData("LƯƠNG VỀ!", 18, "LƯƠNG VỀ!")]
    [InlineData("  ", 18, "")]
    public void Layout_BalancesLinesWithShorterTopOnTies(string text, int maxChars, string expected)
    {
        Assert.Equal(expected, CaptionSplitter.Layout(text, maxChars));
    }

    [Theory]
    [InlineData("một dòng", 1)]
    [InlineData("hai\ndòng", 2)]
    [InlineData("a\nb\nc", 3)]
    public void LineCount_CountsNewlines(string chunk, int expected)
    {
        Assert.Equal(expected, CaptionSplitter.LineCount(chunk));
    }
}
