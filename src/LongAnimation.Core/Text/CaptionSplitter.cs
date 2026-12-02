namespace LongAnimation.Core.Text;

/// <summary>
/// Splits spoken text into on-screen caption chunks. Each chunk fits in <c>maxLines</c> lines of at most
/// <c>maxCharsPerLine</c> characters; lines inside a chunk are separated by <c>'\n'</c> and balanced.
/// </summary>
public static class CaptionSplitter
{
    public static IReadOnlyList<string> Split(string text, int maxCharsPerLine, int maxLines)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCharsPerLine, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLines, 1);

        var words = Words(text);
        if (words.Length == 0)
        {
            return [];
        }

        var breaks = ChooseChunkBreaks(words, maxCharsPerLine, maxLines);
        var chunks = new List<string>(breaks.Count);
        var start = 0;
        foreach (var end in breaks)
        {
            chunks.Add(string.Join('\n', BalanceLines(words[start..end], maxCharsPerLine)));
            start = end;
        }

        return chunks;
    }

    /// <summary>Lays out text as one block with balanced lines (used for on-screen titles).</summary>
    public static string Layout(string text, int maxCharsPerLine)
    {
        var words = Words(text);
        return words.Length == 0 ? "" : string.Join('\n', BalanceLines(words, maxCharsPerLine));
    }

    public static int LineCount(string chunk) => chunk.Count(c => c == '\n') + 1;

    private static string[] Words(string text) =>
        VietnameseText.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Dynamic programming over word boundaries: minimise the squared slack of every chunk (avoids orphan
    /// words) with bonuses for ending chunks at sentence and, less strongly, clause boundaries.
    /// </summary>
    private static List<int> ChooseChunkBreaks(string[] words, int maxChars, int maxLines)
    {
        var n = words.Length;
        var capacity = (double)maxChars * maxLines;
        var sentenceBonus = capacity * capacity / 2;
        var clauseBonus = capacity * capacity / 8;
        var cost = new double[n + 1];
        var previous = new int[n + 1];
        Array.Fill(cost, double.PositiveInfinity);
        cost[0] = 0;

        for (var end = 1; end <= n; end++)
        {
            for (var start = end - 1; start >= 0; start--)
            {
                var slice = words[start..end];
                var fits = GreedyLineCount(slice, maxChars) <= maxLines;
                if (!fits && end - start > 1)
                {
                    break;
                }

                if (double.IsPositiveInfinity(cost[start]))
                {
                    continue;
                }

                var length = JoinedLength(slice);
                var slack = Math.Max(0, capacity - length);
                var candidate = cost[start] + slack * slack;
                if (end < n)
                {
                    var last = words[end - 1];
                    candidate -= VietnameseText.EndsSentence(last) ? sentenceBonus : VietnameseText.EndsClause(last) ? clauseBonus : 0;
                }

                if (candidate < cost[end])
                {
                    cost[end] = candidate;
                    previous[end] = start;
                }
            }
        }

        var breaks = new List<int>();
        for (var end = n; end > 0; end = previous[end])
        {
            breaks.Add(end);
        }

        breaks.Reverse();
        return breaks;
    }

    /// <summary>
    /// Uses the minimum number of lines, then balances their lengths (shorter line on top on ties), preferring
    /// to break after punctuation so phrases such as "số dư" are not split.
    /// </summary>
    private static List<string> BalanceLines(string[] words, int maxChars)
    {
        var lineCount = GreedyLineCount(words, maxChars);
        if (lineCount <= 1)
        {
            return [string.Join(' ', words)];
        }

        var n = words.Length;
        var punctuationBonus = (double)maxChars * maxChars / 4;
        var cost = new double[lineCount + 1, n + 1];
        var previous = new int[lineCount + 1, n + 1];
        for (var l = 0; l <= lineCount; l++)
        {
            for (var i = 0; i <= n; i++)
            {
                cost[l, i] = double.PositiveInfinity;
            }
        }

        cost[0, 0] = 0;
        for (var l = 1; l <= lineCount; l++)
        {
            for (var end = l; end <= n; end++)
            {
                for (var start = l - 1; start < end; start++)
                {
                    if (double.IsPositiveInfinity(cost[l - 1, start]))
                    {
                        continue;
                    }

                    var length = JoinedLength(words[start..end]);
                    var overflow = length > maxChars && end - start > 1;
                    if (overflow)
                    {
                        continue;
                    }

                    // Squared length balances lines; the tiny positional term prefers a shorter top line.
                    var candidate = cost[l - 1, start] + (double)length * length + (l == 1 ? length * 1e-3 : 0);
                    if (l < lineCount && VietnameseText.EndsClause(words[end - 1]))
                    {
                        candidate -= punctuationBonus;
                    }
                    if (candidate < cost[l, end])
                    {
                        cost[l, end] = candidate;
                        previous[l, end] = start;
                    }
                }
            }
        }

        if (double.IsPositiveInfinity(cost[lineCount, n]))
        {
            return [string.Join(' ', words)];
        }

        var lines = new List<string>(lineCount);
        var cursor = n;
        for (var l = lineCount; l >= 1; l--)
        {
            var start = previous[l, cursor];
            lines.Add(string.Join(' ', words[start..cursor]));
            cursor = start;
        }

        lines.Reverse();
        return lines;
    }

    private static int GreedyLineCount(string[] words, int maxChars)
    {
        var lines = 0;
        var current = -1;
        foreach (var word in words)
        {
            var length = VietnameseText.VisibleLength(word);
            if (current < 0)
            {
                lines++;
                current = length;
            }
            else if (current + 1 + length <= maxChars)
            {
                current += 1 + length;
            }
            else
            {
                lines++;
                current = length;
            }
        }

        return lines;
    }

    private static int JoinedLength(string[] words) =>
        words.Sum(VietnameseText.VisibleLength) + Math.Max(0, words.Length - 1);
}
