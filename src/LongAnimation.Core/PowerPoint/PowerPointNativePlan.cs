using LongAnimation.Core.Text;

namespace LongAnimation.Core.PowerPoint;

public enum PowerPointNativeCueKind { HideCaption, ShowSnapshot, StartVoice, ShowCaption }

public sealed record PowerPointNativeCue(int AtMs, PowerPointNativeCueKind Kind, int Index);
public sealed record PowerPointNativeCaption(string Text, int StartMs, int EndMs);
public sealed record PowerPointNativePlan(
    IReadOnlyList<PowerPointNativeCaption> Captions,
    IReadOnlyList<PowerPointNativeCue> Cues);

public static class PowerPointNativePlanner
{
    public static PowerPointNativePlan Plan(PowerPointSlidePlan slide, IReadOnlyList<bool> voices, int fps)
    {
        if (fps is not (12 or 15 or 24 or 25 or 30 or 50 or 60))
            throw new InvalidOperationException("FPS không được hỗ trợ.");
        if (slide.Snapshots.Count == 0 || slide.Lines.Count != slide.Slide.Settings.Lines.Count
            || voices.Count != slide.Lines.Count)
            throw new InvalidOperationException($"Dữ liệu slide {slide.Slide.Index} không nhất quán.");

        var cues = new List<PowerPointNativeCue>();
        for (var i = 1; i < slide.Snapshots.Count; i++)
            cues.Add(new PowerPointNativeCue(slide.Snapshots[i].StartMs, PowerPointNativeCueKind.ShowSnapshot, i));
        for (var i = 0; i < slide.Lines.Count; i++)
        {
            if (voices[i]) cues.Add(new PowerPointNativeCue(slide.Lines[i].StartMs, PowerPointNativeCueKind.StartVoice, i));
        }

        var captions = new List<PowerPointNativeCaption>();
        if (slide.Slide.Settings.Captions)
        {
            for (var i = 0; i < slide.Lines.Count; i++)
            {
                var line = slide.Lines[i];
                var chunks = CaptionSplitter.Split(slide.Slide.Settings.Lines[i].Text, 26, 2);
                var weights = chunks.Select(chunk => Math.Max(1, VietnameseText.VisibleLength(chunk.Replace('\n', ' ')))).ToArray();
                var totalWeight = weights.Sum();
                var cumulative = 0;
                var start = line.StartMs;
                for (var j = 0; j < chunks.Count; j++)
                {
                    cumulative += weights[j];
                    var end = j == chunks.Count - 1
                        ? line.EndMs
                        : line.StartMs + (int)Math.Round(line.DurationMs * (double)cumulative / totalWeight, MidpointRounding.AwayFromZero);
                    if ((long)(end - start) * fps < 1000)
                        throw new InvalidOperationException(
                            $"Slide {slide.Slide.Index}, câu {i + 1}: phụ đề quá dài so với thời lượng. Hãy rút gọn câu hoặc dùng file giọng dài hơn.");
                    var captionIndex = captions.Count;
                    captions.Add(new PowerPointNativeCaption(chunks[j], start, end));
                    cues.Add(new PowerPointNativeCue(start, PowerPointNativeCueKind.ShowCaption, captionIndex));
                    cues.Add(new PowerPointNativeCue(end, PowerPointNativeCueKind.HideCaption, captionIndex));
                    start = end;
                }
            }
        }

        return new PowerPointNativePlan(captions, cues.OrderBy(cue => cue.AtMs).ThenBy(cue => cue.Kind).ToArray());
    }
}
