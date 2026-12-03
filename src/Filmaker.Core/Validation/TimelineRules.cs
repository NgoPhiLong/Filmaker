using Filmaker.Core.Models;
using Filmaker.Core.Text;
using Filmaker.Core.Timelines;

namespace Filmaker.Core.Validation;

/// <summary>Checks that a timeline is internally consistent and renderable.</summary>
public static class TimelineRules
{
    public static void Check(Timeline timeline, string timelineDirectory, IssueSink sink, bool checkFiles)
    {
        CharacterRules.ReportDuplicates(timeline.Assets.Select(a => a.Id), "/assets", "TIMELINE_DUPLICATE_ASSET", "Asset", sink);
        CharacterRules.ReportDuplicates(timeline.Scenes.Select(s => s.Id), "/scenes", "TIMELINE_DUPLICATE_SCENE", "Scene", sink);

        var assets = new Dictionary<string, TimelineAsset>(StringComparer.Ordinal);
        foreach (var asset in timeline.Assets)
        {
            assets.TryAdd(asset.Id, asset);
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        TimelineAsset? Require(string id, string path, params AssetType[] types)
        {
            used.Add(id);
            if (!assets.TryGetValue(id, out var asset))
            {
                sink.Error("TIMELINE_UNKNOWN_ASSET", path, $"Asset '{id}' không có trong /assets.");
                return null;
            }

            if (!types.Contains(asset.Type))
            {
                sink.Error("TIMELINE_ASSET_TYPE", path, $"Asset '{id}' có kiểu {asset.Type.ToString().ToLowerInvariant()}, cần {string.Join("/", types.Select(t => t.ToString().ToLowerInvariant()))}.");
                return null;
            }

            return asset;
        }

        var canvas = timeline.Canvas;
        if ((long)canvas.Width * 16 != (long)canvas.Height * 9)
        {
            sink.Warning("TIMELINE_CANVAS_ASPECT", "/canvas", $"Khung {canvas.Width}x{canvas.Height} không phải 9:16.");
        }

        foreach (var (key, style) in timeline.CaptionStyles)
        {
            if (style.FontAssetId is { } fontAssetId)
            {
                Require(fontAssetId, $"/captionStyles/{key}/fontAssetId", AssetType.Font);
            }
        }

        var voiceIntervals = new List<(int Start, int End, string Path)>();
        var expectedStart = 0;
        for (var i = 0; i < timeline.Scenes.Count; i++)
        {
            var scene = timeline.Scenes[i];
            var path = $"/scenes/{i}";
            if (scene.StartMs > expectedStart)
            {
                sink.Error("TIMELINE_GAP", $"{path}/startMs", $"Khoảng trống {scene.StartMs - expectedStart}ms trước scene '{scene.Id}' (cần startMs = {expectedStart}).");
            }
            else if (scene.StartMs < expectedStart)
            {
                sink.Error("TIMELINE_OVERLAP", $"{path}/startMs", $"Scene '{scene.Id}' chồng lên scene trước {expectedStart - scene.StartMs}ms (cần startMs = {expectedStart}).");
            }

            expectedStart = scene.EndMs;
            CheckTransition(timeline, i, path, sink);

            var visual = Require(scene.Visual.AssetId, $"{path}/visual/assetId", AssetType.Image, AssetType.Video);
            if (scene.Visual.Motion is { } motion)
            {
                if (visual?.Type == AssetType.Video)
                {
                    sink.Warning("TIMELINE_MOTION_IGNORED", $"{path}/visual/motion", "Motion chỉ áp dụng cho ảnh tĩnh; clip video sẽ phát nguyên bản.");
                }
                else if (MotionMath.NeedsClamp(motion))
                {
                    sink.Warning("TIMELINE_MOTION_CLAMPED", $"{path}/visual/motion", "Tâm khung nhìn vượt ra ngoài ảnh ở mức zoom đã chọn; sẽ bị kẹp lại khi render.");
                }
            }

            var overlays = scene.Overlays ?? [];
            for (var k = 0; k < overlays.Count; k++)
            {
                var overlay = overlays[k];
                var overlayPath = $"{path}/overlays/{k}";
                Require(overlay.AssetId, $"{overlayPath}/assetId", AssetType.Image);
                if (overlay.StartMs < 0 || overlay.StartMs >= overlay.EndMs || overlay.EndMs > scene.DurationMs)
                {
                    sink.Error("TIMELINE_OVERLAY_RANGE", overlayPath, $"Thời gian lớp {overlay.StartMs}–{overlay.EndMs}ms nằm ngoài scene ({scene.DurationMs}ms).");
                }
                else
                {
                    static int Frame(int ms, int fps) => (int)Math.Round((long)ms * fps / 1000.0, MidpointRounding.AwayFromZero);
                    if (Frame(scene.StartMs + overlay.StartMs, canvas.Fps) >= Frame(scene.StartMs + overlay.EndMs, canvas.Fps))
                    {
                        sink.Error("TIMELINE_OVERLAY_TOO_SHORT", overlayPath, "Lớp ngắn hơn một khung hình ở frame rate hiện tại.");
                    }
                }

                if (!double.IsFinite(overlay.X) || !double.IsFinite(overlay.Y)
                    || !double.IsFinite(overlay.Width) || !double.IsFinite(overlay.Height)
                    || overlay.X < 0 || overlay.Y < 0 || overlay.Width <= 0 || overlay.Height <= 0
                    || overlay.X + overlay.Width > 1.000001 || overlay.Y + overlay.Height > 1.000001)
                {
                    sink.Error("TIMELINE_OVERLAY_BOUNDS", overlayPath, "Vị trí và kích thước của lớp phải nằm trong khung hình.");
                }

                if (overlay.Animation is { } overlayAnimation)
                {
                    CheckAnimation(overlayAnimation, overlay.EndMs - overlay.StartMs, $"{overlayPath}/animation", sink);
                }
            }

            for (var k = 0; k < scene.Voice.Count; k++)
            {
                var clip = scene.Voice[k];
                var clipPath = $"{path}/voice/{k}";
                var asset = Require(clip.AssetId, $"{clipPath}/assetId", AssetType.Audio);
                CheckClipStart(scene, clip, clipPath, sink);
                if (asset?.DurationMs is { } duration)
                {
                    var start = scene.StartMs + clip.StartMs;
                    voiceIntervals.Add((start, start + duration, clipPath));
                    if (clip.StartMs + duration > scene.DurationMs)
                    {
                        sink.Warning("TIMELINE_VOICE_OVERFLOW", clipPath, $"Giọng '{clip.AssetId}' kéo dài quá hết scene '{scene.Id}' {clip.StartMs + duration - scene.DurationMs}ms.");
                    }

                    if (start + duration > timeline.DurationMs)
                    {
                        sink.Error("TIMELINE_AUDIO_PAST_END", clipPath, $"Giọng '{clip.AssetId}' bị cắt vì kết thúc sau khi video hết.");
                    }
                }
            }

            for (var k = 0; k < scene.Sfx.Count; k++)
            {
                var clip = scene.Sfx[k];
                Require(clip.AssetId, $"{path}/sfx/{k}/assetId", AssetType.Audio);
                CheckClipStart(scene, clip, $"{path}/sfx/{k}", sink);
            }

            CheckCaptions(timeline, scene, path, sink);
        }

        if (timeline.Scenes.Count > 0 && timeline.DurationMs != expectedStart)
        {
            sink.Error("TIMELINE_DURATION_MISMATCH", "/durationMs", $"durationMs = {timeline.DurationMs} nhưng scene cuối kết thúc ở {expectedStart}.");
        }

        voiceIntervals.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 1; i < voiceIntervals.Count; i++)
        {
            if (voiceIntervals[i].Start < voiceIntervals[i - 1].End)
            {
                sink.Warning("TIMELINE_VOICE_OVERLAP", voiceIntervals[i].Path, $"Hai câu thoại chồng lên nhau {voiceIntervals[i - 1].End - voiceIntervals[i].Start}ms.");
            }
        }

        for (var j = 0; j < timeline.Music.Count; j++)
        {
            var cue = timeline.Music[j];
            var path = $"/music/{j}";
            var asset = Require(cue.AssetId, $"{path}/assetId", AssetType.Audio);
            if (cue.StartMs >= cue.EndMs || cue.EndMs > timeline.DurationMs)
            {
                sink.Error("TIMELINE_MUSIC_RANGE", path, $"Đoạn nhạc {cue.StartMs}–{cue.EndMs}ms không hợp lệ (video dài {timeline.DurationMs}ms).");
                continue;
            }

            var length = cue.EndMs - cue.StartMs;
            if (cue.FadeInMs + cue.FadeOutMs > length)
            {
                sink.Warning("TIMELINE_MUSIC_FADE", path, "Tổng fade in/out dài hơn đoạn nhạc; sẽ được rút ngắn khi render.");
            }

            if (!cue.Loop && asset?.DurationMs is { } duration && duration < length)
            {
                sink.Warning("TIMELINE_MUSIC_SHORT", path, $"Nhạc dài {duration}ms nhưng cần {length}ms; bật loop hoặc chọn bài dài hơn.");
            }
        }

        for (var i = 0; i < timeline.Assets.Count; i++)
        {
            var asset = timeline.Assets[i];
            if (!used.Contains(asset.Id))
            {
                sink.Warning("TIMELINE_UNUSED_ASSET", $"/assets/{i}", $"Asset '{asset.Id}' không được dùng.");
            }

            if (checkFiles && !File.Exists(Path.Combine(timelineDirectory, asset.Path.Replace('/', Path.DirectorySeparatorChar))))
            {
                sink.Error("FILE_MISSING", $"/assets/{i}/path", $"Không tìm thấy file '{asset.Path}'.");
            }
        }
    }

    /// <summary>Transitions are centred on the cut, so half of each one eats into the neighbouring scene.</summary>
    private static void CheckTransition(Timeline timeline, int index, string path, IssueSink sink)
    {
        var scene = timeline.Scenes[index];
        if (index == 0 && scene.TransitionIn is not null)
        {
            sink.Error("TIMELINE_FIRST_TRANSITION", $"{path}/transitionIn", "Scene đầu tiên không thể có transitionIn.");
        }

        var incoming = index == 0 ? 0 : scene.TransitionIn?.DurationMs ?? 0;
        var outgoing = index + 1 < timeline.Scenes.Count ? timeline.Scenes[index + 1].TransitionIn?.DurationMs ?? 0 : 0;
        if ((incoming + outgoing) / 2.0 > scene.DurationMs)
        {
            sink.Error("TIMELINE_TRANSITION_TOO_LONG", path, $"Transition vào/ra scene '{scene.Id}' dài hơn chính scene ({scene.DurationMs}ms).");
        }
    }

    private static void CheckClipStart(TimelineScene scene, AudioClip clip, string path, IssueSink sink)
    {
        if (clip.StartMs >= scene.DurationMs)
        {
            sink.Error("TIMELINE_CLIP_OUT_OF_SCENE", $"{path}/startMs", $"startMs = {clip.StartMs} nằm ngoài scene '{scene.Id}' ({scene.DurationMs}ms).");
        }
    }

    private static void CheckCaptions(Timeline timeline, TimelineScene scene, string path, IssueSink sink)
    {
        var byStyle = new Dictionary<string, List<Caption>>(StringComparer.Ordinal);
        for (var k = 0; k < scene.Captions.Count; k++)
        {
            var caption = scene.Captions[k];
            var captionPath = $"{path}/captions/{k}";
            if (caption.StartMs >= caption.EndMs)
            {
                sink.Error("TIMELINE_CAPTION_RANGE", captionPath, $"Caption có startMs ({caption.StartMs}) ≥ endMs ({caption.EndMs}).");
            }
            else if (caption.EndMs > scene.DurationMs)
            {
                sink.Error("TIMELINE_CAPTION_OUT_OF_SCENE", captionPath, $"Caption kết thúc ở {caption.EndMs}ms, sau khi scene '{scene.Id}' hết ({scene.DurationMs}ms).");
            }

            if (!timeline.CaptionStyles.ContainsKey(caption.StyleId))
            {
                sink.Error("TIMELINE_UNKNOWN_STYLE", $"{captionPath}/styleId", $"Kiểu chữ '{caption.StyleId}' không có trong /captionStyles.");
            }

            if (caption.Placement is { } placement
                && (!double.IsFinite(placement.X) || !double.IsFinite(placement.Y)
                    || placement.X < 0 || placement.X > 1 || placement.Y < 0 || placement.Y > 1))
            {
                sink.Error("TIMELINE_CAPTION_POSITION", $"{captionPath}/placement", "Vị trí chữ phải nằm trong khung hình.");
            }

            if (caption.Words is { } words)
            {
                CheckCaptionWords(caption, words, $"{captionPath}/words", sink);
            }

            if (caption.Animation is { } animation)
            {
                if (caption.Placement is null)
                {
                    sink.Error("TIMELINE_LAYER_ANIMATION", $"{captionPath}/animation", "Chỉ chữ có placement mới có chuyển động.");
                }
                else
                {
                    CheckAnimation(animation, caption.EndMs - caption.StartMs, $"{captionPath}/animation", sink);
                }
            }

            if (!byStyle.TryGetValue(caption.StyleId, out var list))
            {
                byStyle[caption.StyleId] = list = [];
            }

            if (list.Any(other => caption.StartMs < other.EndMs && other.StartMs < caption.EndMs))
            {
                sink.Warning("TIMELINE_CAPTION_OVERLAP", captionPath, "Hai caption cùng kiểu hiển thị cùng lúc sẽ bị xếp chồng.");
            }

            list.Add(caption);
        }
    }

    /// <summary>Keyframes ascend inside the layer, hold sane values, and opacity stays renderable as fades.</summary>
    private static void CheckAnimation(LayerAnimation animation, int lengthMs, string path, IssueSink sink)
    {
        foreach (var (name, keys) in LayerAnimations.Tracks(animation))
        {
            var trackPath = $"{path}/{name}";
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                if (key.AtMs < 0 || key.AtMs > lengthMs || (i > 0 && key.AtMs <= keys[i - 1].AtMs))
                {
                    sink.Error("TIMELINE_LAYER_ANIMATION", $"{trackPath}/{i}",
                        $"Keyframe {key.AtMs}ms phải tăng dần và nằm trong lớp (0–{lengthMs}ms).");
                    return;
                }

                var valid = name switch
                {
                    "scale" => double.IsFinite(key.Value) && key.Value > 0 && key.Value <= LayerAnimations.MaxScale,
                    "opacity" => true,
                    _ => double.IsFinite(key.Value) && Math.Abs(key.Value) <= LayerAnimations.MaxOffset,
                };
                if (!valid)
                {
                    sink.Error("TIMELINE_LAYER_ANIMATION", $"{trackPath}/{i}/value", name == "scale"
                        ? $"scale phải lớn hơn 0 và không quá {LayerAnimations.MaxScale}."
                        : $"{name} là độ lệch theo tỉ lệ khung hình, trong khoảng ±{LayerAnimations.MaxOffset}.");
                    return;
                }
            }

            if (name == "opacity" && LayerAnimations.OpacityProblem(keys) is { } problem)
            {
                sink.Error("TIMELINE_LAYER_ANIMATION", trackPath, problem);
            }
        }
    }

    /// <summary>Karaoke words must spell the caption token by token and follow each other inside it.</summary>
    private static void CheckCaptionWords(Caption caption, IReadOnlyList<CaptionWord> words, string path, IssueSink sink)
    {
        var tokens = CaptionAligner.Tokens(caption.Text);
        if (tokens.Length != words.Count || !tokens.SequenceEqual(words.Select(w => w.Text), StringComparer.Ordinal))
        {
            sink.Error("TIMELINE_CAPTION_WORDS", path, $"words phải có đúng {tokens.Length} từ của caption, theo thứ tự (cách nhau bởi dấu cách hoặc xuống dòng).");
            return;
        }

        var previousEnd = caption.StartMs;
        for (var w = 0; w < words.Count; w++)
        {
            var word = words[w];
            if (word.StartMs < previousEnd || word.EndMs < word.StartMs || word.EndMs > caption.EndMs)
            {
                sink.Error("TIMELINE_CAPTION_WORDS", $"{path}/{w}",
                    $"Từ '{word.Text}' ({word.StartMs}–{word.EndMs}ms) phải nằm trong caption ({caption.StartMs}–{caption.EndMs}ms) và sau từ trước đó.");
                return;
            }

            previousEnd = word.EndMs;
        }
    }
}
