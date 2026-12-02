using LongAnimation.Core.Models;
using LongAnimation.Core.Text;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Core.PowerPoint;

public sealed record PowerPointShape(int Id, string Name, PowerPointShapeSettings Settings);

public sealed record PowerPointSlide(
    int Index,
    string Name,
    PowerPointSlideSettings Settings,
    IReadOnlyList<PowerPointShape> Shapes);

public sealed record PowerPointSnapshot(int StartMs, int EndMs, IReadOnlyDictionary<int, bool> Visibility);

public sealed record PowerPointSlidePlan(
    PowerPointSlide Slide,
    int StartMs,
    int DurationMs,
    IReadOnlyList<LineSlot> Lines,
    IReadOnlyList<PowerPointSnapshot> Snapshots);

public static class PowerPointTimelinePlanner
{
    public const int MaxSlides = 60;
    public const int MaxSnapshots = 120;

    private static readonly BrandTiming Timing = new()
    {
        LeadInMs = 150,
        TailMs = 350,
        LineGapMs = 200,
        MinSceneMs = 1000,
        MaxSceneMs = 600_000,
        MaxHookMs = 600_000,
        SyllablesPerSecond = 4.2,
    };

    public static int EstimateLineMs(string text) => VietnameseText.EstimateSpeechMs(text, Timing.SyllablesPerSecond, 1);

    public static IReadOnlyList<PowerPointSlidePlan> Plan(
        IReadOnlyList<PowerPointSlide> slides, IReadOnlyList<IReadOnlyList<int>> lineDurations, int fps)
    {
        if (slides.Count is < 1 or > MaxSlides)
            throw new InvalidOperationException($"Cần từ 1 đến {MaxSlides} slide để xuất video.");
        if (fps is not (12 or 15 or 24 or 25 or 30 or 50 or 60))
            throw new InvalidOperationException("FPS không được hỗ trợ.");
        if (lineDurations.Count != slides.Count)
            throw new InvalidOperationException("Số danh sách thời lượng thoại không khớp số slide.");

        var plans = new List<PowerPointSlidePlan>(slides.Count);
        var cursor = 0;
        var totalSnapshots = 0;
        for (var index = 0; index < slides.Count; index++)
        {
            var plan = PlanSlide(slides[index], lineDurations[index], cursor, fps);
            plans.Add(plan);
            cursor = checked(cursor + plan.DurationMs);
            totalSnapshots += plan.Snapshots.Count;
            if (totalSnapshots > MaxSnapshots)
                throw new InvalidOperationException($"Video có hơn {MaxSnapshots} trạng thái lớp. Hãy giảm số mốc hoặc tách bài trình chiếu.");
        }

        return plans;
    }

    private static PowerPointSlidePlan PlanSlide(PowerPointSlide slide, IReadOnlyList<int> durations, int startMs, int fps)
    {
        PowerPointMetadata.Validate(slide.Settings);
        if (durations.Count != slide.Settings.Lines.Count || durations.Any(duration => duration is <= 0 or > 600_000)
            || durations.Sum(duration => (long)duration) + (long)Math.Max(0, durations.Count - 1) * Timing.LineGapMs
                + Timing.LeadInMs + Timing.TailMs > 600_000)
            throw new InvalidOperationException($"Slide {slide.Index}: thời lượng thoại không hợp lệ.");

        var dialogue = slide.Settings.Lines.Select(line => new DialogueLine { Speaker = Story.Narrator, Text = line.Text }).ToArray();
        var scene = new StoryScene
        {
            Id = $"slide_{slide.Index}",
            Beat = Beat.Development,
            EstimatedDurationSec = slide.Settings.MinimumDurationMs / 1000.0,
            Location = "powerpoint",
            Camera = CameraShot.MediumShot,
            Action = "slide",
            Characters = [],
            Dialogue = dialogue,
        };
        var timing = SceneTiming.Plan(scene, Timing, durations);
        var duration = Math.Max(slide.Settings.MinimumDurationMs, timing.DurationMs);
        if (duration > 600_000)
            throw new InvalidOperationException($"Slide {slide.Index}: tổng thời lượng thoại vượt quá 600 giây.");

        var ranges = new List<(PowerPointShape Shape, int Start, int End)>();
        var ids = new HashSet<int>();
        foreach (var shape in slide.Shapes)
        {
            PowerPointMetadata.Validate(shape.Settings);
            if (shape.Id <= 0 || !ids.Add(shape.Id))
                throw new InvalidOperationException($"Slide {slide.Index}: ID hình không hợp lệ hoặc bị trùng.");
            var start = Resolve(shape.Settings.StartMs, shape.Settings.StartLine, timing.Lines, 0, slide, shape);
            var end = Resolve(shape.Settings.EndMs, shape.Settings.EndLine, timing.Lines, duration, slide, shape);
            if (start < 0 || start >= end || end > duration)
                throw new InvalidOperationException($"Slide {slide.Index}, hình '{shape.Name}': mốc {start}–{end}ms nằm ngoài slide ({duration}ms).");
            ranges.Add((shape, start, end));
        }

        var boundaries = ranges.SelectMany(range => new[] { range.Start, range.End })
            .Append(0).Append(duration).Distinct().Order().ToArray();
        var snapshots = new List<PowerPointSnapshot>(boundaries.Length - 1);
        for (var i = 0; i < boundaries.Length - 1; i++)
        {
            var from = boundaries[i];
            var to = boundaries[i + 1];
            if ((long)(to - from) * fps < 1000)
                throw new InvalidOperationException($"Slide {slide.Index}: các mốc {from} và {to}ms quá gần nhau ở {fps} fps.");
            snapshots.Add(new PowerPointSnapshot(from, to,
                ranges.ToDictionary(range => range.Shape.Id, range => range.Start <= from && from < range.End)));
        }

        return new PowerPointSlidePlan(slide, startMs, duration, timing.Lines, snapshots);
    }

    private static int Resolve(int? ms, int? line, IReadOnlyList<LineSlot> lines, int fallback, PowerPointSlide slide, PowerPointShape shape)
    {
        if (line is { } number)
        {
            if (number > lines.Count)
                throw new InvalidOperationException($"Slide {slide.Index}, hình '{shape.Name}': không có câu số {number}.");
            return lines[number - 1].StartMs;
        }

        return ms ?? fallback;
    }
}
