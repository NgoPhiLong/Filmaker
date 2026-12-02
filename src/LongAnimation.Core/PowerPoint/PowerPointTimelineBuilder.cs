using LongAnimation.Core.Models;

namespace LongAnimation.Core.PowerPoint;

public sealed record PowerPointVoice(string Path, int DurationMs);

public sealed record PowerPointPreparedSlide(
    PowerPointSlidePlan Plan,
    IReadOnlyList<string> SnapshotPaths,
    IReadOnlyList<PowerPointVoice?> Voices);

public sealed record PowerPointSlideFit(int Width, int Height, double X, double Y, double NormalizedWidth, double NormalizedHeight);

public static class PowerPointTimelineBuilder
{
    public static PowerPointSlideFit Fit(double slideWidth, double slideHeight, int width, int height)
    {
        if (!double.IsFinite(slideWidth) || !double.IsFinite(slideHeight) || slideWidth <= 0 || slideHeight <= 0
            || width <= 0 || height <= 0)
            throw new InvalidOperationException("Kích thước slide hoặc video không hợp lệ.");
        var scale = Math.Min(width / slideWidth, height / slideHeight);
        var fittedWidth = Math.Clamp((int)Math.Round(slideWidth * scale, MidpointRounding.AwayFromZero), 1, width);
        var fittedHeight = Math.Clamp((int)Math.Round(slideHeight * scale, MidpointRounding.AwayFromZero), 1, height);
        return new PowerPointSlideFit(
            fittedWidth, fittedHeight,
            (width - fittedWidth) / 2.0 / width, (height - fittedHeight) / 2.0 / height,
            (double)fittedWidth / width, (double)fittedHeight / height);
    }

    public static Timeline Build(
        string id, string title, int width, int height, int fps,
        double slideWidth, double slideHeight, IReadOnlyList<PowerPointPreparedSlide> slides)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
            throw new InvalidOperationException("Video cần ID và tiêu đề.");
        if (slides.Count is < 1 or > PowerPointTimelinePlanner.MaxSlides
            || width < 2 || height < 2 || width % 2 != 0 || height % 2 != 0 || (long)width * 16 != (long)height * 9)
            throw new InvalidOperationException("Số slide hoặc kích thước video 9:16 không hợp lệ.");
        var fit = Fit(slideWidth, slideHeight, width, height);
        var assets = new List<TimelineAsset>();
        var scenes = new List<TimelineScene>();
        var expectedStart = 0;
        var captions = false;
        foreach (var prepared in slides)
        {
            var plan = prepared.Plan;
            if (plan.StartMs != expectedStart || plan.Snapshots.Count != prepared.SnapshotPaths.Count
                || plan.Lines.Count != prepared.Voices.Count || plan.Snapshots.Count == 0)
                throw new InvalidOperationException($"Dữ liệu đã chuẩn bị cho slide {plan.Slide.Index} không nhất quán.");
            var prefix = $"slide_{plan.Slide.Index}";
            var images = new List<string>(prepared.SnapshotPaths.Count);
            for (var i = 0; i < prepared.SnapshotPaths.Count; i++)
            {
                var assetId = $"{prefix}_state_{i + 1}";
                images.Add(assetId);
                assets.Add(new TimelineAsset { Id = assetId, Type = AssetType.Image, Path = prepared.SnapshotPaths[i] });
            }

            var overlays = new List<TimelineOverlay>();
            for (var i = 1; i < plan.Snapshots.Count; i++)
            {
                var snapshot = plan.Snapshots[i];
                overlays.Add(new TimelineOverlay
                {
                    AssetId = images[i],
                    StartMs = snapshot.StartMs,
                    EndMs = snapshot.EndMs,
                    X = fit.X,
                    Y = fit.Y,
                    Width = fit.NormalizedWidth,
                    Height = fit.NormalizedHeight,
                });
            }

            var voice = new List<AudioClip>();
            var sceneCaptions = new List<Caption>();
            for (var i = 0; i < plan.Lines.Count; i++)
            {
                var line = plan.Lines[i];
                if (prepared.Voices[i] is { } recording)
                {
                    if (recording.DurationMs <= 0 || recording.DurationMs != line.DurationMs)
                        throw new InvalidOperationException($"Thời lượng file giọng câu {i + 1} của slide {plan.Slide.Index} không nhất quán.");
                    var assetId = $"{prefix}_voice_{i + 1}";
                    assets.Add(new TimelineAsset { Id = assetId, Type = AssetType.Audio, Path = recording.Path, DurationMs = recording.DurationMs });
                    voice.Add(new AudioClip { AssetId = assetId, StartMs = line.StartMs, GainDb = 0 });
                }

                if (plan.Slide.Settings.Captions)
                {
                    captions = true;
                    sceneCaptions.Add(new Caption
                    {
                        Text = plan.Slide.Settings.Lines[i].Text,
                        StartMs = line.StartMs,
                        EndMs = line.EndMs,
                        StyleId = "dialogue",
                    });
                }
            }

            scenes.Add(new TimelineScene
            {
                Id = prefix,
                StartMs = plan.StartMs,
                DurationMs = plan.DurationMs,
                Visual = new TimelineVisual { AssetId = images[0], Fit = VisualFit.Contain },
                Voice = voice,
                Sfx = [],
                Captions = sceneCaptions,
                Overlays = overlays,
            });
            expectedStart = checked(expectedStart + plan.DurationMs);
        }

        var styles = new Dictionary<string, TimelineCaptionStyle>(StringComparer.Ordinal);
        if (captions)
        {
            styles.Add("dialogue", new TimelineCaptionStyle
            {
                FontFamily = "Arial",
                SizePx = Math.Max(16, width / 15),
                Color = "#FFFFFF",
                OutlineColor = "#1E1E1E",
                OutlinePx = Math.Max(1, width / 180.0),
                ShadowPx = Math.Max(0.5, width / 540.0),
                Position = CaptionPosition.Bottom,
                MarginV = height / 20,
                MarginL = width / 20,
                MarginR = width / 20,
                Uppercase = false,
            });
        }

        return new Timeline
        {
            SchemaVersion = 1,
            Id = id,
            Title = title,
            Generator = "Long Animation PowerPoint",
            Canvas = new TimelineCanvas { Width = width, Height = height, Fps = fps, Background = "#FFF8E7" },
            DurationMs = expectedStart,
            Assets = assets,
            CaptionStyles = styles,
            Scenes = scenes,
            Music = [],
            Audio = new TimelineAudio { TargetLufs = -14, TruePeakDb = -1.5, DuckMusicUnderVoice = false, Normalize = true },
        };
    }
}
