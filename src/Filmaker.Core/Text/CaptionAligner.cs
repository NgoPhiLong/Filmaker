using System.Text;
using Filmaker.Core.Scripts;

namespace Filmaker.Core.Text;

/// <summary>
/// Times of one caption chunk relative to the start of its voice line. <see cref="Words"/> holds one entry per
/// space-separated token of the chunk (punctuation included) when the chunk could be matched to the spoken words.
/// </summary>
public sealed record AlignedChunk(int StartMs, int EndMs, IReadOnlyList<SpokenWord>? Words);

/// <summary>
/// Decides when each caption chunk of a voice line is shown. With word timings from the speech service a chunk
/// appears when its first word is spoken; without them the line is shared out by the number of characters.
/// </summary>
public static class CaptionAligner
{
    /// <summary>Shortest time a chunk stays on screen when word timings move the boundaries.</summary>
    public const int MinCaptionMs = 500;

    /// <param name="chunks">Caption chunks of one line, lines inside a chunk separated by <c>'\n'</c>.</param>
    /// <param name="voiceMs">Length of the voice line.</param>
    /// <param name="spanMs">Time until the next line starts or the scene ends; the last chunk stays until then.</param>
    /// <param name="spoken">Spoken words with their time in the voice audio, or <c>null</c>.</param>
    /// <param name="textIsSpoken">
    /// The chunks show the spoken text itself. When the caption is written differently, only the first and last
    /// word are used, to skip silence before and after the speech.
    /// </param>
    public static IReadOnlyList<AlignedChunk> Align(
        IReadOnlyList<string> chunks, int voiceMs, int spanMs, IReadOnlyList<SpokenWord>? spoken, bool textIsSpoken)
    {
        if (chunks.Count == 0)
        {
            return [];
        }

        spanMs = Math.Max(0, spanMs);
        var bounds = new int[chunks.Count + 1];
        bounds[^1] = spanMs;
        if (spoken is not { Count: > 0 })
        {
            Proportional(chunks, bounds, 0, voiceMs);
            return Result(bounds, null);
        }

        var match = textIsSpoken ? WordMatch.Create(chunks, spoken) : null;
        if (match is null)
        {
            Proportional(chunks, bounds, spoken[0].StartMs, spoken[^1].EndMs);
        }
        else
        {
            for (var c = 1; c < chunks.Count; c++)
            {
                bounds[c] = match.ChunkStart(c);
            }
        }

        for (var c = 1; c < chunks.Count; c++)
        {
            bounds[c] = Math.Clamp(bounds[c], 0, spanMs);
        }

        EnforceMinimum(bounds);
        return Result(bounds, match?.Tokens(bounds));
    }

    /// <summary>Lowercase letters and digits only, so spoken words and written text can be compared.</summary>
    internal static string Key(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString();
    }

    internal static string[] Tokens(string chunk) => chunk.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private static void Proportional(IReadOnlyList<string> chunks, int[] bounds, int fromMs, int toMs)
    {
        var weights = chunks.Select(c => Math.Max(1, VietnameseText.VisibleLength(c.Replace('\n', ' ')))).ToArray();
        var total = weights.Sum();
        var cumulative = 0;
        for (var c = 1; c < chunks.Count; c++)
        {
            cumulative += weights[c - 1];
            bounds[c] = fromMs + (int)Math.Round((toMs - fromMs) * (double)cumulative / total, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>Gives every chunk at least <see cref="MinCaptionMs"/> (less when the line is too short for that).</summary>
    private static void EnforceMinimum(int[] bounds)
    {
        var count = bounds.Length - 1;
        var span = bounds[^1];
        var minimum = Math.Min(MinCaptionMs, span / count);
        for (var c = 1; c < count; c++)
        {
            bounds[c] = Math.Clamp(bounds[c], bounds[c - 1] + minimum, span - (count - c) * minimum);
        }
    }

    private static AlignedChunk[] Result(int[] bounds, IReadOnlyList<SpokenWord>[]? words) =>
        Enumerable.Range(0, bounds.Length - 1)
            .Select(c => new AlignedChunk(bounds[c], bounds[c + 1], words?[c]))
            .ToArray();

    /// <summary>Character-level mapping between the caption text and the spoken words.</summary>
    private sealed class WordMatch
    {
        private readonly IReadOnlyList<string> _chunks;
        private readonly IReadOnlyList<SpokenWord> _spoken;
        private readonly int[] _wordKeyStart;
        private readonly int[] _wordKeyLength;
        private readonly int[] _owner;
        private readonly int[] _chunkKeyStart;

        private WordMatch(IReadOnlyList<string> chunks, IReadOnlyList<SpokenWord> spoken, string[] wordKeys, int[] chunkKeyStart)
        {
            _chunks = chunks;
            _spoken = spoken;
            _chunkKeyStart = chunkKeyStart;
            _wordKeyStart = new int[spoken.Count];
            _wordKeyLength = wordKeys.Select(key => key.Length).ToArray();
            _owner = new int[wordKeys.Sum(key => key.Length)];
            var position = 0;
            for (var w = 0; w < wordKeys.Length; w++)
            {
                _wordKeyStart[w] = position;
                for (var i = 0; i < wordKeys[w].Length; i++)
                {
                    _owner[position++] = w;
                }
            }
        }

        public static WordMatch? Create(IReadOnlyList<string> chunks, IReadOnlyList<SpokenWord> spoken)
        {
            var wordKeys = spoken.Select(word => Key(word.Text)).ToArray();
            var spokenKey = string.Concat(wordKeys);
            var chunkKeys = chunks.Select(Key).ToArray();
            if (spokenKey.Length == 0 || !string.Equals(spokenKey, string.Concat(chunkKeys), StringComparison.Ordinal))
            {
                return null;
            }

            var chunkKeyStart = new int[chunks.Count];
            for (var c = 1; c < chunks.Count; c++)
            {
                chunkKeyStart[c] = chunkKeyStart[c - 1] + chunkKeys[c - 1].Length;
            }

            return new WordMatch(chunks, spoken, wordKeys, chunkKeyStart);
        }

        private int KeyLength => _owner.Length;

        public int ChunkStart(int chunk) => StartAt(_chunkKeyStart[chunk]);

        /// <summary>Per-token times, kept inside the chunk bounds.</summary>
        public IReadOnlyList<SpokenWord>[] Tokens(int[] bounds)
        {
            var result = new IReadOnlyList<SpokenWord>[_chunks.Count];
            for (var c = 0; c < _chunks.Count; c++)
            {
                var (from, to) = (bounds[c], bounds[c + 1]);
                var position = _chunkKeyStart[c];
                var previousEnd = from;
                var tokens = new List<SpokenWord>();
                foreach (var token in CaptionAligner.Tokens(_chunks[c]))
                {
                    var length = Key(token).Length;
                    var start = length == 0 ? previousEnd : Math.Clamp(StartAt(position), previousEnd, to);
                    var end = length == 0 ? start : Math.Clamp(EndAt(position + length), start, to);
                    tokens.Add(new SpokenWord(token, start, end));
                    position += length;
                    previousEnd = end;
                }

                result[c] = tokens;
            }

            return result;
        }

        /// <summary>Time at which the key character at <paramref name="position"/> starts being spoken.</summary>
        private int StartAt(int position) =>
            position >= KeyLength ? EndAt(KeyLength) : Interpolate(_owner[position], position);

        /// <summary>Time at which the key characters before <paramref name="position"/> have been spoken.</summary>
        private int EndAt(int position) =>
            position <= 0 ? StartAt(0) : Interpolate(_owner[position - 1], position);

        private int Interpolate(int word, int position)
        {
            var spoken = _spoken[word];
            var fraction = (double)(position - _wordKeyStart[word]) / _wordKeyLength[word];
            return spoken.StartMs + (int)Math.Round((spoken.EndMs - spoken.StartMs) * fraction, MidpointRounding.AwayFromZero);
        }
    }
}
