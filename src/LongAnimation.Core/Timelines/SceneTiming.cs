using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Text;

namespace LongAnimation.Core.Timelines;

public static class MotionMath
{
    private const double Precision = 1e4;

    /// <summary>
    /// At zoom <paramref name="scale"/> the visible window is 1/scale of the image, so its centre must stay
    /// within [1/(2·scale), 1 − 1/(2·scale)] to never show outside the picture.
    /// </summary>
    public static (double Min, double Max) CenterRange(double scale)
    {
        var half = 1.0 / (2 * Math.Max(1.0, scale));
        return (Math.Ceiling(half * Precision) / Precision, Math.Floor((1 - half) * Precision) / Precision);
    }

    public static double ClampCenter(double scale, double center)
    {
        var (min, max) = CenterRange(scale);
        return min > max ? 0.5 : Math.Clamp(center, min, max);
    }

    public static bool NeedsClamp(MotionPreset motion) =>
        FrameNeedsClamp(motion.From) || FrameNeedsClamp(motion.To);

    public static MotionPreset Clamp(MotionPreset motion) =>
        motion with { From = ClampFrame(motion.From), To = ClampFrame(motion.To) };

    private static bool FrameNeedsClamp(MotionFrame frame) =>
        Math.Abs(ClampCenter(frame.Scale, frame.X) - frame.X) > 1e-9
        || Math.Abs(ClampCenter(frame.Scale, frame.Y) - frame.Y) > 1e-9;

    private static MotionFrame ClampFrame(MotionFrame frame) =>
        frame with { X = ClampCenter(frame.Scale, frame.X), Y = ClampCenter(frame.Scale, frame.Y) };
}

public sealed record LineSlot(int StartMs, int DurationMs)
{
    public int EndMs => StartMs + DurationMs;
}

public sealed record ScenePlan(IReadOnlyList<LineSlot> Lines, int DurationMs);

/// <summary>How dialogue lines are laid out inside a scene (shared by validation estimates and the builder).</summary>
public static class SceneTiming
{
    public static int ToMs(double seconds) => (int)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);

    public static ScenePlan Plan(StoryScene scene, BrandTiming timing, IReadOnlyList<int> lineDurationsMs)
    {
        if (scene.Dialogue.Count == 0)
        {
            return new ScenePlan([], Math.Max(ToMs(scene.EstimatedDurationSec), timing.MinSceneMs));
        }

        var cursor = timing.LeadInMs;
        var slots = new List<LineSlot>(scene.Dialogue.Count);
        for (var i = 0; i < scene.Dialogue.Count; i++)
        {
            var line = scene.Dialogue[i];
            cursor += ToMs(line.PauseBeforeSec ?? 0);
            slots.Add(new LineSlot(cursor, lineDurationsMs[i]));
            cursor += lineDurationsMs[i] + ToMs(line.PauseAfterSec ?? 0);
            if (i < scene.Dialogue.Count - 1)
            {
                cursor += timing.LineGapMs;
            }
        }

        return new ScenePlan(slots, Math.Max(cursor + timing.TailMs, timing.MinSceneMs));
    }

    public static double SpeedFor(DialogueLine line, StudioLibrary library)
    {
        if (line.Speed is { } speed)
        {
            return speed;
        }

        return line.Speaker == Story.Narrator
            ? library.Brand.Audio.NarratorVoice.DefaultSpeed ?? 1.0
            : library.FindCharacter(line.Speaker)?.Voice.DefaultSpeed ?? 1.0;
    }

    public static int EstimateLineMs(DialogueLine line, StudioLibrary library) =>
        VietnameseText.EstimateSpeechMs(line.Text, library.Brand.Timing.SyllablesPerSecond, SpeedFor(line, library));

    public static ScenePlan EstimatePlan(StoryScene scene, StudioLibrary library) =>
        Plan(scene, library.Brand.Timing, scene.Dialogue.Select(line => EstimateLineMs(line, library)).ToArray());
}
