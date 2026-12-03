using System.Globalization;
using System.Text;
using Filmaker.Core.Models;
using Filmaker.Core.Timelines;

namespace Filmaker.Media;

/// <summary>Frame-exact placement of one scene in the output.</summary>
/// <param name="Start">First frame of the scene (at the cut).</param>
/// <param name="Frames">Frames between this cut and the next one.</param>
/// <param name="TransitionFrames">Length of the incoming transition (0 = hard cut).</param>
/// <param name="Lead">Frames rendered before the cut for the incoming transition.</param>
/// <param name="Trail">Frames rendered after the next cut for the outgoing transition.</param>
public sealed record SceneFrames(int Start, int Frames, int TransitionFrames, int Lead, int Trail)
{
    public int SegmentFrames => Lead + Frames + Trail;
}

public sealed record FramePlan(int Fps, int TotalFrames, IReadOnlyList<SceneFrames> Scenes)
{
    public double TotalSeconds => (double)TotalFrames / Fps;
}

public enum AudioBus { Voice, Sfx, Music }

/// <summary>One audio input of the mix. <paramref name="StartMs"/> is absolute.</summary>
public sealed record AudioInput(string Path, AudioBus Bus, int StartMs, double GainDb, MusicCue? Cue = null);

public sealed record AudioMixGraph(IReadOnlyList<string> InputArguments, string Graph);

/// <summary>Pure builders for FFmpeg filtergraphs (no process calls, fully unit-testable).</summary>
public static class FilterGraphBuilder
{
    public const string VideoOutput = "vout";
    public const string AudioOutput = "aout";
    public const int SampleRate = 48000;

    public static FramePlan PlanFrames(Timeline timeline)
    {
        var fps = timeline.Canvas.Fps;
        int ToFrame(int ms) => (int)Math.Round((long)ms * fps / 1000.0, MidpointRounding.AwayFromZero);

        var total = ToFrame(timeline.DurationMs);
        var count = timeline.Scenes.Count;
        var starts = timeline.Scenes.Select(s => ToFrame(s.StartMs)).ToArray();
        var lengths = new int[count];
        for (var i = 0; i < count; i++)
        {
            lengths[i] = (i + 1 < count ? starts[i + 1] : total) - starts[i];
            if (lengths[i] < 1)
            {
                throw new RenderException($"Scene '{timeline.Scenes[i].Id}' ngắn hơn một khung hình.");
            }
        }

        var transitions = new int[count];
        for (var i = 1; i < count; i++)
        {
            if (timeline.Scenes[i].TransitionIn is { Type: not TransitionType.Cut, DurationMs: > 0 } transition)
            {
                var frames = Math.Max(2, ToFrame(transition.DurationMs));
                frames = Math.Min(frames, Math.Min(lengths[i - 1], lengths[i]));
                transitions[i] = frames >= 2 ? frames : 0;
            }
        }

        var scenes = new List<SceneFrames>(count);
        for (var i = 0; i < count; i++)
        {
            var lead = transitions[i] / 2;
            var next = i + 1 < count ? transitions[i + 1] : 0;
            scenes.Add(new SceneFrames(starts[i], lengths[i], transitions[i], lead, next - next / 2));
        }

        return new FramePlan(fps, total, scenes);
    }

    /// <summary>
    /// Video graph: input <c>i</c> is the visual of scene <c>i</c>. Still images are looped to their segment
    /// length and animated with zoompan (on a 2× canvas to avoid jitter); clips are conformed to the canvas.
    /// Segments are joined with xfade (centred on the cut) or concat, then captions are burned in.
    /// </summary>
    public static string BuildVideoGraph(
        Timeline timeline, FramePlan plan, IReadOnlyList<AssetType> visualTypes, string? subtitleFile,
        string? fontsDirectory, IReadOnlyDictionary<string, int>? overlayInputs = null)
    {
        var canvas = timeline.Canvas;
        var f = canvas.Fps;
        var graph = new StringBuilder();
        var overlaySources = new Dictionary<string, Queue<string>>(StringComparer.Ordinal);
        var allOverlays = timeline.Scenes.SelectMany(scene => scene.Overlays ?? []).ToList();
        foreach (var group in allOverlays.GroupBy(overlay => overlay.AssetId, StringComparer.Ordinal))
        {
            if (overlayInputs is null || !overlayInputs.TryGetValue(group.Key, out var input))
            {
                throw new RenderException($"Không có đầu vào cho lớp '{group.Key}'.");
            }

            var count = group.Count();
            if (count == 1)
            {
                overlaySources[group.Key] = new Queue<string>([$"{input}:v"]);
                continue;
            }

            var labels = Enumerable.Range(0, count).Select(index => $"layer_source_{input}_{index}").ToArray();
            graph.Append(CultureInfo.InvariantCulture, $"[{input}:v]split={count}");
            foreach (var label in labels) graph.Append('[').Append(label).Append(']');
            graph.Append(";\n");
            overlaySources[group.Key] = new Queue<string>(labels);
        }

        for (var i = 0; i < timeline.Scenes.Count; i++)
        {
            var scene = timeline.Scenes[i];
            var frame = plan.Scenes[i];
            var frames = frame.SegmentFrames;
            graph.Append(CultureInfo.InvariantCulture, $"[{i}:v]");
            graph.Append(visualTypes[i] == AssetType.Video
                ? ClipChain(canvas, scene.Visual.Fit, frames, $"v{i}")
                : StillChain(canvas, scene.Visual.Fit, scene.Visual.Motion, frames, $"v{i}"));
            var overlays = scene.Overlays ?? [];
            if (overlays.Count == 0)
            {
                graph.Append(CultureInfo.InvariantCulture, $"[v{i}];\n");
                continue;
            }

            var currentScene = $"v{i}_base";
            graph.Append('[').Append(currentScene).Append("];\n");
            for (var j = 0; j < overlays.Count; j++)
            {
                var overlay = overlays[j];
                if (overlay.StartMs < 0 || overlay.StartMs >= overlay.EndMs || overlay.EndMs > scene.DurationMs
                    || !double.IsFinite(overlay.X) || !double.IsFinite(overlay.Y)
                    || !double.IsFinite(overlay.Width) || !double.IsFinite(overlay.Height)
                    || overlay.X < 0 || overlay.Y < 0 || overlay.Width <= 0 || overlay.Height <= 0
                    || overlay.X + overlay.Width > 1.000001 || overlay.Y + overlay.Height > 1.000001)
                {
                    throw new RenderException($"Lớp '{overlay.AssetId}' trong scene '{scene.Id}' có thời gian hoặc bố cục không hợp lệ.");
                }

                static int ToFrame(int ms, int fps) => (int)Math.Round((long)ms * fps / 1000.0, MidpointRounding.AwayFromZero);
                var start = overlay.StartMs == 0 ? 0 : ToFrame(scene.StartMs + overlay.StartMs, f) - frame.Start + frame.Lead;
                var end = overlay.EndMs == scene.DurationMs ? frames : ToFrame(scene.StartMs + overlay.EndMs, f) - frame.Start + frame.Lead;
                if (start >= end)
                {
                    throw new RenderException($"Lớp '{overlay.AssetId}' trong scene '{scene.Id}' ngắn hơn một khung hình.");
                }

                var x = (int)Math.Round(canvas.Width * overlay.X, MidpointRounding.AwayFromZero);
                var y = (int)Math.Round(canvas.Height * overlay.Y, MidpointRounding.AwayFromZero);
                var width = Math.Max(1, (int)Math.Round(canvas.Width * overlay.Width, MidpointRounding.AwayFromZero));
                var height = Math.Max(1, (int)Math.Round(canvas.Height * overlay.Height, MidpointRounding.AwayFromZero));
                var enabled = $"gte(n,{start})*lt(n,{end})";
                var source = overlaySources[overlay.AssetId].Dequeue();
                var image = $"v{i}_image{j}";
                var joined = j == overlays.Count - 1 ? $"v{i}" : $"v{i}_layer{j}";
                if (overlay.Animation is { } animation)
                {
                    int KeyFrame(int atMs) => ToFrame(scene.StartMs + overlay.StartMs + atMs, f) - frame.Start + frame.Lead;
                    var layer = AnimatedLayer(source, image, $"v{i}_l{j}", animation, KeyFrame, canvas, width, height, frames, overlay.WhiteBackplate == true,
                        $"Lớp '{overlay.AssetId}' trong scene '{scene.Id}'");
                    graph.Append(layer.Chain);
                    graph.Append(CultureInfo.InvariantCulture,
                        $"[{currentScene}][{image}]overlay=x='{x}+({width}-w)/2{layer.OffsetX}':y='{y}+({height}-h)/2{layer.OffsetY}':shortest=1:enable='{enabled}':format=auto,format=yuv420p[{joined}];\n");
                    currentScene = joined;
                    continue;
                }

                if (overlay.WhiteBackplate == true)
                {
                    var plate = $"v{i}_plate{j}";
                    graph.Append(CultureInfo.InvariantCulture,
                        $"[{currentScene}]drawbox=x={x}:y={y}:w={width}:h={height}:color=white:t=fill:enable='{enabled}'[{plate}];\n");
                    currentScene = plate;
                }

                graph.Append(CultureInfo.InvariantCulture,
                    $"[{source}]scale={width}:{height}:force_original_aspect_ratio=decrease:flags=lanczos,format=rgba,setsar=1,loop=loop={frames - 1}:size=1:start=0,setpts=N/{f}/TB,settb=1/{f}[{image}];\n");
                graph.Append(CultureInfo.InvariantCulture,
                    $"[{currentScene}][{image}]overlay=x='{x}+({width}-w)/2':y='{y}+({height}-h)/2':shortest=1:enable='{enabled}':format=auto,format=yuv420p[{joined}];\n");
                currentScene = joined;
            }
        }

        var current = "v0";
        for (var i = 1; i < timeline.Scenes.Count; i++)
        {
            var frames = plan.Scenes[i];
            var joined = $"j{i}";
            graph.Append(CultureInfo.InvariantCulture, $"[{current}][v{i}]");
            if (frames.TransitionFrames > 0)
            {
                var name = XfadeName(timeline.Scenes[i].TransitionIn!.Type);
                graph.Append(CultureInfo.InvariantCulture,
                    $"xfade=transition={name}:duration={Seconds(frames.TransitionFrames, f)}:offset={Seconds(frames.Start - frames.Lead, f)}");
            }
            else
            {
                graph.Append("concat=n=2:v=1:a=0");
            }

            graph.Append(CultureInfo.InvariantCulture, $",setpts=N/{f}/TB,settb=1/{f}[{joined}];\n");
            current = joined;
        }

        graph.Append(CultureInfo.InvariantCulture, $"[{current}]");
        if (subtitleFile is not null)
        {
            graph.Append("ass=filename=").Append(FilterValue(subtitleFile));
            if (fontsDirectory is not null)
            {
                graph.Append(":fontsdir=").Append(FilterValue(fontsDirectory));
            }

            graph.Append(',');
        }

        graph.Append(CultureInfo.InvariantCulture, $"format=yuv420p[{VideoOutput}]");
        return graph.ToString();
    }

    /// <param name="label">Unique prefix for the intermediate pads a blurred fill needs.</param>
    internal static string StillChain(TimelineCanvas canvas, VisualFit fit, MotionPreset? motion, int frames, string label)
    {
        int w = canvas.Width, h = canvas.Height, f = canvas.Fps;
        var chain = new StringBuilder();
        chain.Append(FitChain(canvas, fit, 2 * w, 2 * h, label));
        chain.Append(CultureInfo.InvariantCulture, $",format=yuv420p,loop=loop={frames - 1}:size=1:start=0,setpts=N/{f}/TB,");
        var (z, x, y) = ZoompanExpressions(motion ?? StaticMotion, frames, f);
        chain.Append(CultureInfo.InvariantCulture, $"zoompan=z='{z}':x='{x}':y='{y}':d=1:s={w}x{h}:fps={f},setsar=1,format=yuv420p,settb=1/{f}");
        return chain.ToString();
    }

    internal static string ClipChain(TimelineCanvas canvas, VisualFit fit, int frames, string label)
    {
        var f = canvas.Fps;
        return string.Create(CultureInfo.InvariantCulture,
            $"fps={f},{FitChain(canvas, fit, canvas.Width, canvas.Height, label)},format=yuv420p,trim=end_frame={frames},setpts=PTS-STARTPTS,"
            + $"tpad=stop={frames}:stop_mode=clone,trim=end_frame={frames},setpts=PTS-STARTPTS,settb=1/{f},setpts=N/{f}/TB");
    }

    private static string FitChain(TimelineCanvas canvas, VisualFit fit, int width, int height, string label) => fit switch
    {
        VisualFit.Contain => string.Create(CultureInfo.InvariantCulture,
            $"scale={width}:{height}:force_original_aspect_ratio=decrease:flags=lanczos,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color={FfmpegColor(canvas.Background)},setsar=1"),
        VisualFit.ContainBlur => BlurFillChain(width, height, label),
        _ => string.Create(CultureInfo.InvariantCulture,
            $"scale={width}:{height}:force_original_aspect_ratio=increase:flags=lanczos,crop={width}:{height},setsar=1"),
    };

    /// <summary>
    /// Contained picture over a darkened, blurred cover-crop of itself. The fill is blurred at quarter size
    /// (cheap even for clips) with a sigma proportional to that size, so the look does not depend on resolution.
    /// </summary>
    internal static string BlurFillChain(int width, int height, string label)
    {
        var fillWidth = Math.Max(2, width / 8 * 2);
        var fillHeight = Math.Max(2, height / 8 * 2);
        var sigma = Number(Math.Max(1, Math.Min(fillWidth, fillHeight) / 27.0), "0.#");
        string fill = $"{label}_fill", picture = $"{label}_fit";
        return string.Create(CultureInfo.InvariantCulture,
            $"split=2[{fill}_in][{picture}_in];\n"
            + $"[{fill}_in]scale={fillWidth}:{fillHeight}:force_original_aspect_ratio=increase:flags=bilinear,crop={fillWidth}:{fillHeight},"
            + $"gblur=sigma={sigma},eq=brightness=-0.08,scale={width}:{height}:flags=bicubic,setsar=1[{fill}];\n"
            + $"[{picture}_in]scale={width}:{height}:force_original_aspect_ratio=decrease:flags=lanczos,setsar=1[{picture}];\n"
            + $"[{fill}][{picture}]overlay=x=(W-w)/2:y=(H-h)/2,setsar=1");
    }

    private static readonly MotionPreset StaticMotion = new()
    {
        From = new MotionFrame { Scale = 1, X = 0.5, Y = 0.5 },
        To = new MotionFrame { Scale = 1, X = 0.5, Y = 0.5 },
        Easing = Easing.Linear,
    };

    /// <summary>zoompan expressions for a Ken Burns move; <c>on</c> is the output frame index of this segment.</summary>
    internal static (string Zoom, string X, string Y) ZoompanExpressions(MotionPreset motion, int frames, int fps)
    {
        motion = MotionMath.Clamp(motion);
        var progress = $"min(on/{Math.Max(frames - 1, 1)},1)";
        var eased = EaseExpression(motion.Easing, progress);

        string Lerp(double from, double to) =>
            Math.Abs(to - from) < 1e-9 ? Number(from) : $"({Number(from)}+({Number(to - from)})*{eased})";

        var zoom = Lerp(motion.From.Scale, motion.To.Scale);
        var centerX = Lerp(motion.From.X, motion.To.X);
        var centerY = Lerp(motion.From.Y, motion.To.Y);
        string shakeX = "", shakeY = "";
        if (motion.Shake is { Amplitude: > 0 } shake)
        {
            var decay = shake.Decay == true ? $"*(1-{progress})" : "";
            var phase = $"2*PI*{Number(shake.FrequencyHz)}*on/{fps}";
            shakeX = $"+{Number(shake.Amplitude)}*iw*sin({phase}){decay}";
            shakeY = $"+{Number(shake.Amplitude)}*ih*sin({phase}+1.3){decay}";
        }

        return (zoom,
            $"clip({centerX}*iw-iw/zoom/2{shakeX},0,iw-iw/zoom)",
            $"clip({centerY}*ih-ih/zoom/2{shakeY},0,ih-ih/zoom)");
    }

    /// <summary>FFmpeg form of <see cref="LayerAnimations.Ease"/> for a progress expression in [0, 1].</summary>
    internal static string EaseExpression(Easing? easing, string progress) => easing switch
    {
        Easing.EaseIn => $"pow({progress},2)",
        Easing.EaseOut => $"(1-pow(1-{progress},2))",
        Easing.EaseInOut => $"(1-cos(PI*{progress}))/2",
        _ => progress,
    };

    internal sealed record AnimatedLayerChain(string Chain, string OffsetX, string OffsetY);

    /// <summary>
    /// Filters for a keyframed still layer: the picture (on its white plate, so the plate moves with it) is looped
    /// over the segment, scaled per frame and faded through its alpha; the returned offsets are appended to the
    /// overlay position. <paramref name="keyFrame"/> maps a time from the layer start to a segment frame.
    /// </summary>
    internal static AnimatedLayerChain AnimatedLayer(
        string source, string output, string label, LayerAnimation animation, Func<int, int> keyFrame,
        TimelineCanvas canvas, int width, int height, int frames, bool whitePlate, string name)
    {
        var fps = canvas.Fps;
        var chain = new StringBuilder();
        var fit = $"scale={width}:{height}:force_original_aspect_ratio=decrease:flags=lanczos,format=rgba,setsar=1";
        if (whitePlate)
        {
            chain.Append(CultureInfo.InvariantCulture, $"[{source}]{fit}[{label}_picture];\n");
            chain.Append(CultureInfo.InvariantCulture, $"color=c=white:s={width}x{height}:r={fps},format=rgba,trim=end_frame=1,setsar=1[{label}_plate];\n");
            chain.Append(CultureInfo.InvariantCulture, $"[{label}_plate][{label}_picture]overlay=x=(W-w)/2:y=(H-h)/2:format=rgb,format=rgba");
        }
        else
        {
            chain.Append(CultureInfo.InvariantCulture, $"[{source}]{fit}");
        }

        chain.Append(CultureInfo.InvariantCulture, $",loop=loop={frames - 1}:size=1:start=0,setpts=N/{fps}/TB,settb=1/{fps}");

        // Fades go first: fade cannot follow a per-frame size change (overlay can).
        if (animation.Opacity is { Count: > 0 } opacity)
        {
            if (LayerAnimations.OpacityProblem(opacity) is { } problem)
            {
                throw new RenderException($"{name}: {problem}");
            }

            var (fadeIn, fadeOut) = LayerAnimations.Fades(opacity);
            foreach (var (type, window) in new[] { ("in", fadeIn), ("out", fadeOut) })
            {
                if (window is null) continue;
                var first = keyFrame(window.StartMs);
                var length = Math.Max(1, keyFrame(window.EndMs) - first);
                chain.Append(CultureInfo.InvariantCulture, $",fade=t={type}:s={Math.Max(0, first)}:n={length}:alpha=1");
            }
        }

        if (animation.Scale is { Count: > 0 } scale)
        {
            var factor = TrackExpression(scale, keyFrame, 1);
            chain.Append(CultureInfo.InvariantCulture,
                $",scale=w='max(1,round(iw*{factor}))':h='max(1,round(ih*{factor}))':eval=frame:flags=bicubic");
        }

        chain.Append(CultureInfo.InvariantCulture, $"[{output}];\n");
        string Offset(IReadOnlyList<Keyframe>? track, int size) =>
            track is { Count: > 0 } ? $"+{TrackExpression(track, keyFrame, size)}" : "";
        return new AnimatedLayerChain(chain.ToString(), Offset(animation.X, canvas.Width), Offset(animation.Y, canvas.Height));
    }

    /// <summary>
    /// Piecewise expression of a keyframe track in the overlay/scale frame counter <c>n</c>, multiplied by
    /// <paramref name="unit"/>; values hold before the first and after the last keyframe.
    /// </summary>
    internal static string TrackExpression(IReadOnlyList<Keyframe> track, Func<int, int> keyFrame, double unit)
    {
        var keys = track.Select(key => (Frame: keyFrame(key.AtMs), Value: key.Value * unit, key.Easing)).ToList();
        var expression = Number(keys[^1].Value);
        for (var k = keys.Count - 1; k >= 1; k--)
        {
            var (from, to) = (keys[k - 1], keys[k]);
            if (to.Frame <= from.Frame) continue;
            var delta = to.Value - from.Value;
            var segment = Math.Abs(delta) < 1e-9
                ? Number(from.Value)
                : $"({Number(from.Value)}+({Number(delta)})*{EaseExpression(to.Easing, $"(n-{from.Frame})/{to.Frame - from.Frame}")})";
            expression = $"if(lt(n,{to.Frame}),{segment},{expression})";
        }

        return keys[0].Frame > 0 ? $"if(lt(n,{keys[0].Frame}),{Number(keys[0].Value)},{expression})" : expression;
    }

    /// <summary>
    /// Audio mix (pass 1): every clip is resampled to 48 kHz stereo, gained and delayed to its absolute start;
    /// voice/SFX/music buses are summed without normalisation and music is ducked under the voice.
    /// </summary>
    public static AudioMixGraph BuildAudioMix(IReadOnlyList<AudioInput> inputs, double totalSeconds, bool duckMusic)
    {
        var arguments = new List<string>();
        var graph = new StringBuilder();
        var total = Number(totalSeconds, "0.######");
        var buses = new Dictionary<AudioBus, List<string>> { [AudioBus.Voice] = [], [AudioBus.Sfx] = [], [AudioBus.Music] = [] };
        for (var k = 0; k < inputs.Count; k++)
        {
            var input = inputs[k];
            if (input.Cue is { Loop: true })
            {
                arguments.AddRange(["-stream_loop", "-1"]);
            }

            arguments.AddRange(["-i", input.Path]);
            var label = $"a{k}";
            graph.Append(CultureInfo.InvariantCulture, $"[{k}:a]aresample={SampleRate},aformat=sample_fmts=fltp:channel_layouts=stereo");
            if (input.Cue is { } cue)
            {
                var length = (cue.EndMs - cue.StartMs) / 1000.0;
                var fadeIn = cue.FadeInMs / 1000.0;
                var fadeOut = cue.FadeOutMs / 1000.0;
                if (fadeIn + fadeOut > length)
                {
                    var scale = length / (fadeIn + fadeOut);
                    fadeIn *= scale;
                    fadeOut *= scale;
                }

                graph.Append(CultureInfo.InvariantCulture, $",atrim=duration={Number(length, "0.######")},asetpts=PTS-STARTPTS");
                AppendVolume(graph, input.GainDb);
                if (fadeIn > 0)
                {
                    graph.Append(CultureInfo.InvariantCulture, $",afade=t=in:st=0:d={Number(fadeIn, "0.###")}");
                }

                if (fadeOut > 0)
                {
                    graph.Append(CultureInfo.InvariantCulture, $",afade=t=out:st={Number(length - fadeOut, "0.###")}:d={Number(fadeOut, "0.###")}");
                }
            }
            else
            {
                AppendVolume(graph, input.GainDb);
            }

            if (input.StartMs > 0)
            {
                graph.Append(CultureInfo.InvariantCulture, $",adelay=delays={input.StartMs}:all=1");
            }

            graph.Append(CultureInfo.InvariantCulture, $"[{label}];\n");
            buses[input.Bus].Add(label);
        }

        var voice = MixBus(graph, buses[AudioBus.Voice], "voice");
        var sfx = MixBus(graph, buses[AudioBus.Sfx], "sfx");
        var music = MixBus(graph, buses[AudioBus.Music], "music");
        if (music is not null)
        {
            graph.Append(CultureInfo.InvariantCulture, $"[{music}]apad=whole_dur={total}[music_bed];\n");
            music = "music_bed";
            if (duckMusic && voice is not null)
            {
                graph.Append(CultureInfo.InvariantCulture, $"[{voice}]asplit=2[voice_main][voice_key];\n");
                graph.Append(CultureInfo.InvariantCulture, $"[voice_key]apad=whole_dur={total}[voice_sc];\n");
                graph.Append(CultureInfo.InvariantCulture, $"[{music}][voice_sc]sidechaincompress=threshold=0.03:ratio=6:attack=20:release=400[music_ducked];\n");
                voice = "voice_main";
                music = "music_ducked";
            }
        }

        var streams = new[] { voice, sfx, music }.OfType<string>().ToList();
        var tail = string.Create(CultureInfo.InvariantCulture, $"apad=whole_dur={total},atrim=duration={total}[{AudioOutput}]");
        if (streams.Count == 0)
        {
            graph.Append(CultureInfo.InvariantCulture, $"anullsrc=r={SampleRate}:cl=stereo,atrim=duration={total}[{AudioOutput}]");
        }
        else if (streams.Count == 1)
        {
            graph.Append(CultureInfo.InvariantCulture, $"[{streams[0]}]{tail}");
        }
        else
        {
            graph.Append(string.Concat(streams.Select(s => $"[{s}]")));
            graph.Append(CultureInfo.InvariantCulture, $"amix=inputs={streams.Count}:normalize=0:duration=longest:dropout_transition=0,{tail}");
        }

        return new AudioMixGraph(arguments, graph.ToString());
    }

    /// <summary>Final audio chain (pass 3) applied to the mixed WAV: linear gain and, if needed, a peak limiter.</summary>
    public static string BuildFinalAudio(int inputIndex, double totalSeconds, LoudnessPlan? loudness)
    {
        var total = Number(totalSeconds, "0.######");
        var chain = new StringBuilder();
        chain.Append(CultureInfo.InvariantCulture, $"[{inputIndex}:a]");
        if (loudness is not null)
        {
            if (Math.Abs(loudness.GainDb) > 1e-9)
            {
                chain.Append(CultureInfo.InvariantCulture, $"volume={Number(loudness.GainDb, "0.##")}dB,");
            }

            if (loudness.UsesLimiter)
            {
                // level=0 disables alimiter's auto make-up gain; latency=1 removes the look-ahead delay (keeps A/V sync).
                var ceiling = Math.Clamp(Math.Pow(10, loudness.LimiterCeilingDb / 20), 0.0625, 1);
                chain.Append(CultureInfo.InvariantCulture, $"alimiter=limit={Number(ceiling, "0.####")}:attack=2:release=80:level=0:latency=1,");
            }
        }

        chain.Append(CultureInfo.InvariantCulture, $"aresample={SampleRate},apad=whole_dur={total},atrim=duration={total}[{AudioOutput}]");
        return chain.ToString();
    }

    /// <summary>EBU R128 measurement (integrated loudness and true peak) printed as JSON on stderr.</summary>
    public static string LoudnormMeasureFilter(TimelineAudio audio) =>
        string.Create(CultureInfo.InvariantCulture, $"loudnorm=I={Number(audio.TargetLufs)}:TP={Number(audio.TruePeakDb)}:LRA=11:print_format=json");

    /// <summary>Maps schema transition names to FFmpeg xfade names (<c>fade_black</c> → <c>fadeblack</c>).</summary>
    public static string XfadeName(TransitionType type) => type.ToString().ToLowerInvariant();

    internal static string Seconds(int frames, int fps) => Number((double)frames / fps, "0.#########");

    private static string? MixBus(StringBuilder graph, List<string> labels, string name)
    {
        if (labels.Count == 0)
        {
            return null;
        }

        if (labels.Count == 1)
        {
            return labels[0];
        }

        graph.Append(string.Concat(labels.Select(l => $"[{l}]")));
        graph.Append(CultureInfo.InvariantCulture, $"amix=inputs={labels.Count}:normalize=0:duration=longest:dropout_transition=0[{name}];\n");
        return name;
    }

    private static void AppendVolume(StringBuilder graph, double gainDb)
    {
        if (Math.Abs(gainDb) > 1e-9)
        {
            graph.Append(CultureInfo.InvariantCulture, $",volume={Number(gainDb)}dB");
        }
    }

    private static string FfmpegColor(string hex) => "0x" + hex.TrimStart('#')[..6].ToUpperInvariant();

    /// <summary>
    /// Filter option values are parsed twice by FFmpeg, so only simple relative paths (resolved against the
    /// working directory) are accepted instead of attempting multi-level escaping of drive letters and spaces.
    /// </summary>
    internal static string FilterValue(string value) =>
        value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '/')
            ? value
            : throw new ArgumentException($"Đường dẫn trong filtergraph phải là đường dẫn tương đối đơn giản: '{value}'.", nameof(value));

    private static string Number(double value, string format = "0.####") => value.ToString(format, CultureInfo.InvariantCulture);
}
