using Filmaker.Core.Models;

namespace Filmaker.Core.Timelines;

/// <summary>Fade of a layer's opacity between two times measured from the start of the layer.</summary>
public sealed record FadeWindow(int StartMs, int EndMs);

/// <summary>Compiles story entrance/exit presets into keyframes and evaluates keyframe tracks.</summary>
public static class LayerAnimations
{
    public const int DefaultDurationMs = 350;
    /// <summary>Slide distance as a fraction of the canvas width.</summary>
    public const double SlideX = 0.15;
    /// <summary>Slide distance as a fraction of the canvas height.</summary>
    public const double SlideY = 0.08;
    public const double PopScale = 0.6;
    /// <summary>Largest offset a track may hold, as a fraction of the canvas.</summary>
    public const double MaxOffset = 1;
    public const double MaxScale = 4;

    /// <summary>
    /// Keyframes for a layer of <paramref name="lengthMs"/> that enters with <paramref name="entrance"/> and leaves
    /// with <paramref name="exit"/>, each lasting <paramref name="durationMs"/> (shortened so both fit in the layer).
    /// <c>null</c> when nothing moves.
    /// </summary>
    /// <param name="moveFromX">Offset of the previous position, used by <see cref="LayerEntrance.Move"/>.</param>
    public static LayerAnimation? FromPresets(LayerEntrance? entrance, LayerExit? exit, int lengthMs, int durationMs, double moveFromX = 0)
    {
        if (durationMs <= 0 || lengthMs <= 0)
        {
            return null;
        }

        var inMs = entrance is null ? 0 : Math.Min(durationMs, exit is null ? lengthMs : lengthMs / 2);
        var outMs = exit is null ? 0 : Math.Min(durationMs, lengthMs - inMs);
        Track x = new(), y = new(), scale = new(), opacity = new();
        if (inMs > 0)
        {
            switch (entrance)
            {
                case LayerEntrance.Move:
                    if (Math.Abs(moveFromX) > 1e-9)
                    {
                        x.Add(0, moveFromX).Add(inMs, 0, Easing.EaseInOut);
                    }

                    break;
                case LayerEntrance.Pop:
                    scale.Add(0, PopScale).Add(inMs, 1, Easing.EaseOut);
                    opacity.Add(0, 0).Add(inMs, 1);
                    break;
                case { } slide when Slide(slide) is { } travel:
                    (travel.Dx != 0 ? x : y).Add(0, -(travel.Dx + travel.Dy)).Add(inMs, 0, Easing.EaseOut);
                    opacity.Add(0, 0).Add(inMs, 1);
                    break;
                default:
                    opacity.Add(0, 0).Add(inMs, 1);
                    break;
            }
        }

        if (outMs > 0)
        {
            var from = lengthMs - outMs;
            if (exit is { } leave && Slide(leave) is { } travel)
            {
                (travel.Dx != 0 ? x : y).Add(from, 0).Add(lengthMs, travel.Dx + travel.Dy, Easing.EaseIn);
            }

            opacity.Add(from, 1).Add(lengthMs, 0);
        }

        var animation = new LayerAnimation { X = x.Keys, Y = y.Keys, Scale = scale.Keys, Opacity = opacity.Keys };
        return animation is { X: null, Y: null, Scale: null, Opacity: null } ? null : animation;
    }

    /// <summary>Unit direction of travel of a slide preset (x right, y down); <c>null</c> for other presets.</summary>
    private static (double Dx, double Dy)? Slide(LayerEntrance entrance) => entrance switch
    {
        LayerEntrance.SlideLeft => (-SlideX, 0),
        LayerEntrance.SlideRight => (SlideX, 0),
        LayerEntrance.SlideUp => (0, -SlideY),
        LayerEntrance.SlideDown => (0, SlideY),
        _ => null,
    };

    private static (double Dx, double Dy)? Slide(LayerExit exit) => exit switch
    {
        LayerExit.SlideLeft => (-SlideX, 0),
        LayerExit.SlideRight => (SlideX, 0),
        LayerExit.SlideUp => (0, -SlideY),
        LayerExit.SlideDown => (0, SlideY),
        _ => null,
    };

    public static double Ease(Easing? easing, double progress)
    {
        var p = Math.Clamp(progress, 0, 1);
        return easing switch
        {
            Easing.EaseIn => p * p,
            Easing.EaseOut => 1 - (1 - p) * (1 - p),
            Easing.EaseInOut => (1 - Math.Cos(Math.PI * p)) / 2,
            _ => p,
        };
    }

    /// <summary>Value of a strictly ascending track at <paramref name="atMs"/> from the start of the layer.</summary>
    public static double Sample(IReadOnlyList<Keyframe> track, double atMs)
    {
        if (atMs <= track[0].AtMs)
        {
            return track[0].Value;
        }

        for (var i = 1; i < track.Count; i++)
        {
            if (atMs <= track[i].AtMs)
            {
                var previous = track[i - 1];
                var progress = (atMs - previous.AtMs) / (track[i].AtMs - previous.AtMs);
                return previous.Value + (track[i].Value - previous.Value) * Ease(track[i].Easing, progress);
            }
        }

        return track[^1].Value;
    }

    /// <summary>
    /// Why an opacity track cannot be rendered as fades, or <c>null</c> if it can: values must be 0 or 1, changes
    /// linear, and the layer may fade in once and then fade out once.
    /// </summary>
    public static string? OpacityProblem(IReadOnlyList<Keyframe> opacity)
    {
        if (opacity.Any(key => key.Value is not (0 or 1)))
        {
            return "opacity chỉ nhận giá trị 0 hoặc 1.";
        }

        var rises = 0;
        var falls = 0;
        for (var i = 1; i < opacity.Count; i++)
        {
            if (opacity[i].Value == opacity[i - 1].Value) continue;
            if (opacity[i].Easing is not (null or Easing.Linear))
            {
                return "opacity chỉ chuyển đổi tuyến tính (linear).";
            }

            if (opacity[i].Value > opacity[i - 1].Value)
            {
                if (rises > 0 || falls > 0) return "opacity chỉ được hiện dần một lần rồi mờ dần một lần.";
                rises++;
            }
            else
            {
                if (falls > 0) return "opacity chỉ được mờ dần một lần.";
                falls++;
            }
        }

        return opacity[0].Value == 0 && rises == 0 ? "opacity khiến lớp bị ẩn suốt thời gian hiển thị." : null;
    }

    /// <summary>Fade in/out windows of an opacity track accepted by <see cref="OpacityProblem"/>.</summary>
    public static (FadeWindow? In, FadeWindow? Out) Fades(IReadOnlyList<Keyframe> opacity)
    {
        FadeWindow? fadeIn = null, fadeOut = null;
        for (var i = 1; i < opacity.Count; i++)
        {
            var window = new FadeWindow(opacity[i - 1].AtMs, opacity[i].AtMs);
            if (opacity[i].Value > opacity[i - 1].Value) fadeIn = window;
            else if (opacity[i].Value < opacity[i - 1].Value) fadeOut = window;
        }

        return (fadeIn, fadeOut);
    }

    /// <summary>All keyframe times of the animation, ascending and distinct.</summary>
    public static IReadOnlyList<int> KeyTimes(LayerAnimation animation) =>
        Tracks(animation).SelectMany(track => track.Keys).Select(key => key.AtMs).Distinct().Order().ToList();

    public static IEnumerable<(string Name, IReadOnlyList<Keyframe> Keys)> Tracks(LayerAnimation animation)
    {
        if (animation.X is { Count: > 0 } x) yield return ("x", x);
        if (animation.Y is { Count: > 0 } y) yield return ("y", y);
        if (animation.Scale is { Count: > 0 } scale) yield return ("scale", scale);
        if (animation.Opacity is { Count: > 0 } opacity) yield return ("opacity", opacity);
    }

    private sealed class Track
    {
        private readonly List<Keyframe> _keys = [];

        public IReadOnlyList<Keyframe>? Keys => _keys.Count == 0 ? null : _keys;

        /// <summary>Appends a keyframe; one that repeats the last time and value is dropped.</summary>
        public Track Add(int atMs, double value, Easing? easing = null)
        {
            value = Math.Round(value, 4);
            if (_keys.Count > 0 && _keys[^1].AtMs == atMs && _keys[^1].Value == value)
            {
                return this;
            }

            _keys.Add(new Keyframe { AtMs = atMs, Value = value, Easing = easing });
            return this;
        }
    }
}
