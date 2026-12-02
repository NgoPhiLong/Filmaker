using System.Globalization;
using System.Text;

namespace LongAnimation.Core.Text;

public static class VietnameseText
{
    /// <summary>NFC-normalises and collapses all whitespace runs to single spaces.</summary>
    public static string Clean(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(normalized.Length);
        var pendingSpace = false;
        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>Number of user-perceived characters (grapheme clusters).</summary>
    public static int VisibleLength(string text) => new StringInfo(text).LengthInTextElements;

    /// <summary>
    /// Vietnamese writes one syllable per space-separated token. Digit-only tokens are read digit by digit
    /// as an approximation ("30" → "ba mươi").
    /// </summary>
    public static int CountSyllables(string text)
    {
        var count = 0;
        foreach (var token in Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Any(char.IsLetter))
            {
                count++;
            }
            else
            {
                count += token.Count(char.IsDigit);
            }
        }

        return count;
    }

    /// <summary>Rough speaking time used until a real voice file exists.</summary>
    public static int EstimateSpeechMs(string text, double syllablesPerSecond, double speed)
    {
        var cleaned = Clean(text);
        var syllables = Math.Max(1, CountSyllables(cleaned));
        var seconds = syllables / (syllablesPerSecond * Math.Max(0.1, speed));

        // Natural pauses on punctuation inside the line (the final mark is covered by tail/gap timing).
        var trimmed = cleaned.TrimEnd('.', '!', '?', '…', ' ', '"', '\'', ')');
        seconds += 0.15 * trimmed.Count(c => c is ',' or ';' or ':');
        seconds += 0.3 * CountSentenceBreaks(trimmed);
        return (int)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
    }

    public static bool EndsSentence(string word)
    {
        var trimmed = word.TrimEnd('"', '\'', ')', '»', '”');
        return trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?') || trimmed.EndsWith('…');
    }

    /// <summary>True when a natural pause follows the word: end of sentence, comma, semicolon, colon or a dash.</summary>
    public static bool EndsClause(string word)
    {
        var trimmed = word.TrimEnd('"', '\'', ')', '»', '”');
        return EndsSentence(word) || trimmed.EndsWith(',') || trimmed.EndsWith(';') || trimmed.EndsWith(':') || trimmed is "-" or "–" or "—";
    }

    private static int CountSentenceBreaks(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(EndsSentence);
}
