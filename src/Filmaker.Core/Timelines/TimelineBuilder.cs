using Filmaker.Core.Models;
using Filmaker.Core.Prompts;
using Filmaker.Core.Scripts;
using Filmaker.Core.Studio;
using Filmaker.Core.Text;
using Filmaker.Core.Validation;

namespace Filmaker.Core.Timelines;

public sealed record TimelineBuildOptions
{
    /// <summary>Generate storyboard cards for scenes that have neither an image nor a clip.</summary>
    public bool Placeholders { get; init; }

    /// <summary>Compose missing scene images from the studio's character and background designs.</summary>
    public bool Compose { get; init; }

    /// <summary>Music file that overrides <c>story.musicId</c>.</summary>
    public string? MusicFile { get; init; }
}

public sealed record TimelineBuildResult
{
    public required Timeline Timeline { get; init; }
    public required string TimelinePath { get; init; }
    public required int VoiceLines { get; init; }
    public required int RecordedVoiceLines { get; init; }
    public required IReadOnlyList<string> PlaceholderScenes { get; init; }
}

/// <summary>
/// Resolves the media of a validated story (images/clips, voice files, brand fonts/SFX/music), measures it and
/// lays everything out on a frame-exact, self-contained timeline written next to story.json.
/// </summary>
public sealed class TimelineBuilder(IMediaProbe probe, IPlaceholderImageGenerator? placeholderGenerator = null, ISceneImageComposer? sceneComposer = null)
{
    public const string TimelineFileName = "timeline.json";
    public const string Generator = "filmaker build-timeline";

    public async Task<TimelineBuildResult?> BuildAsync(
        Story story,
        string storyPath,
        StudioLibrary library,
        TimelineBuildOptions options,
        IssueSink sink,
        CancellationToken cancellationToken)
    {
        var run = new Run(this, story, Path.GetDirectoryName(Path.GetFullPath(storyPath))!, library, options, sink, cancellationToken);
        return await run.ExecuteAsync().ConfigureAwait(false);
    }

    private sealed record SceneDraft(
        StoryScene Scene,
        int DurationMs,
        TimelineVisual? Visual,
        IReadOnlyList<AudioClip> Voice,
        IReadOnlyList<AudioClip> Sfx,
        IReadOnlyList<Caption> Captions,
        IReadOnlyList<TimelineOverlay>? Overlays);

    private sealed class Run(
        TimelineBuilder owner,
        Story story,
        string storyDirectory,
        StudioLibrary library,
        TimelineBuildOptions options,
        IssueSink sink,
        CancellationToken cancellationToken)
    {
        private readonly StudioLibrary _library = library;
        private readonly Brand _brand = library.Brand;
        private readonly List<TimelineAsset> _sceneAssets = [];
        private readonly List<TimelineAsset> _sfxAssets = [];
        private readonly List<TimelineAsset> _fontAssets = [];
        private readonly List<string> _placeholderScenes = [];
        private int _voiceLines;
        private int _recordedVoiceLines;

        public async Task<TimelineBuildResult?> ExecuteAsync()
        {
            var errorsBefore = sink.ErrorCount;
            var drafts = new List<SceneDraft>(story.Scenes.Count);
            for (var i = 0; i < story.Scenes.Count; i++)
            {
                drafts.Add(await BuildSceneAsync(i).ConfigureAwait(false));
            }

            var scenes = new List<TimelineScene>(drafts.Count);
            var cursor = 0;
            for (var i = 0; i < drafts.Count; i++)
            {
                var draft = drafts[i];
                scenes.Add(new TimelineScene
                {
                    Id = draft.Scene.Id,
                    StartMs = cursor,
                    DurationMs = draft.DurationMs,
                    TransitionIn = i == 0 ? null : ResolveTransition(i, drafts[i - 1].DurationMs, draft.DurationMs),
                    Visual = draft.Visual ?? new TimelineVisual { AssetId = "missing", Fit = VisualFit.Cover },
                    Voice = draft.Voice,
                    Sfx = draft.Sfx,
                    Captions = draft.Captions,
                    Overlays = draft.Overlays,
                });
                cursor += draft.DurationMs;
            }

            var totalMs = cursor;
            if (totalMs < _brand.Video.MinDurationSec * 1000 || totalMs > _brand.Video.MaxDurationSec * 1000)
            {
                sink.Warning("BUILD_DURATION_RANGE", "/scenes",
                    $"Video dài {totalMs / 1000.0:0.0}s, ngoài khoảng {_brand.Video.MinDurationSec:0.#}–{_brand.Video.MaxDurationSec:0.#}s của brand.");
            }

            var captionStyles = BuildCaptionStyles(drafts);
            var (musicAssets, music) = await BuildMusicAsync(totalMs).ConfigureAwait(false);
            if (sink.ErrorCount > errorsBefore)
            {
                return null;
            }

            var timelinePath = Path.Combine(storyDirectory, TimelineFileName);
            var timeline = new Timeline
            {
                Schema = StudioLibrary.SchemaReference(_library.Root, storyDirectory, DocumentKind.Timeline),
                SchemaVersion = 1,
                Id = story.Id,
                Title = story.Title,
                StoryId = story.Id,
                Generator = Generator,
                Canvas = new TimelineCanvas
                {
                    Width = _brand.Video.Width,
                    Height = _brand.Video.Height,
                    Fps = story.Presentation is { } presentation ? presentation.Fps ?? 15 : _brand.Video.Fps,
                    Background = _brand.Video.Background,
                },
                DurationMs = totalMs,
                Assets = [.. _fontAssets, .. _sceneAssets, .. _sfxAssets, .. musicAssets],
                CaptionStyles = captionStyles,
                Scenes = scenes,
                Music = music,
                Audio = new TimelineAudio
                {
                    TargetLufs = _brand.Audio.TargetLufs,
                    TruePeakDb = _brand.Audio.TruePeakDb,
                    DuckMusicUnderVoice = _brand.Audio.DuckMusicUnderVoice,
                    Normalize = true,
                },
            };

            return new TimelineBuildResult
            {
                Timeline = timeline,
                TimelinePath = timelinePath,
                VoiceLines = _voiceLines,
                RecordedVoiceLines = _recordedVoiceLines,
                PlaceholderScenes = _placeholderScenes,
            };
        }

        private async Task<SceneDraft> BuildSceneAsync(int index)
        {
            var scene = story.Scenes[index];
            var path = $"/scenes/{index}";

            var (voiceAssets, voiceRefs, durations, recorded, spokenWords) = await ResolveVoiceAsync(scene, path).ConfigureAwait(false);
            var plan = SceneTiming.Plan(scene, _brand.Timing, durations);
            if (recorded > 0)
            {
                if (plan.DurationMs > _brand.Timing.MaxSceneMs)
                {
                    sink.Warning("BUILD_SCENE_TOO_LONG", path, $"Scene '{scene.Id}' dài {plan.DurationMs / 1000.0:0.0}s theo file giọng (> {_brand.Timing.MaxSceneMs / 1000.0:0.0}s); nên tách scene.");
                }

                if (index == 0 && scene.Beat == Beat.Hook && plan.DurationMs > _brand.Timing.MaxHookMs)
                {
                    sink.Warning("BUILD_HOOK_TOO_LONG", path, $"Hook dài {plan.DurationMs / 1000.0:0.0}s theo file giọng (> {_brand.Timing.MaxHookMs / 1000.0:0.0}s).");
                }
            }

            var visual = story.Presentation is null
                ? await ResolveVisualAsync(index, scene, path, plan.DurationMs).ConfigureAwait(false)
                : await ResolveLayeredBackgroundAsync(scene, path, plan.DurationMs).ConfigureAwait(false);
            _sceneAssets.AddRange(voiceAssets);

            var voice = voiceRefs.Select(v => new AudioClip
            {
                AssetId = v.AssetId,
                StartMs = plan.Lines[v.LineIndex].StartMs,
                GainDb = Math.Clamp(_brand.Audio.VoiceGainDb, -60, 20),
            }).ToList();

            var sfx = await BuildSfxAsync(scene, path, plan.DurationMs).ConfigureAwait(false);
            var captions = BuildCaptions(scene, path, plan, spokenWords);
            var overlays = story.Presentation is null
                ? null
                : await BuildLayersAsync(scene, path, plan, captions).ConfigureAwait(false);
            return new SceneDraft(scene, plan.DurationMs, visual, voice, sfx, captions, overlays);
        }

        /// <returns>Voice assets, which line uses which asset, line durations, how many lines have a voice file, and the
        /// spoken words of each line when the speech service recorded them for exactly that file.</returns>
        private async Task<(List<TimelineAsset> Assets, List<(int LineIndex, string AssetId)> Refs, int[] Durations, int Recorded, IReadOnlyList<SpokenWord>?[] Words)> ResolveVoiceAsync(StoryScene scene, string path)
        {
            var assets = new List<TimelineAsset>();
            var refs = new List<(int, string)>();
            var durations = new int[scene.Dialogue.Count];
            var words = new IReadOnlyList<SpokenWord>?[scene.Dialogue.Count];
            var missing = new List<string>();
            for (var k = 0; k < scene.Dialogue.Count; k++)
            {
                var line = scene.Dialogue[k];
                _voiceLines++;
                durations[k] = SceneTiming.EstimateLineMs(line, _library);
                var relative = AssetConventions.Find(storyDirectory, AssetConventions.VoiceFolder, $"{scene.Id}-{k + 1}", AssetConventions.AudioExtensions)
                    ?? (scene.Dialogue.Count == 1
                        ? AssetConventions.Find(storyDirectory, AssetConventions.VoiceFolder, scene.Id, AssetConventions.AudioExtensions)
                        : null);
                if (relative is null)
                {
                    missing.Add(AssetConventions.VoiceFile(scene.Id, k + 1));
                    continue;
                }

                var info = await ProbeAsync(relative, $"{path}/dialogue/{k}", "file giọng").ConfigureAwait(false);
                if (info is null)
                {
                    continue;
                }

                if (!info.HasAudio || info.DurationMs is not > 0)
                {
                    sink.Error("BUILD_VOICE_INVALID", $"{path}/dialogue/{k}", $"File giọng '{relative}' không có âm thanh đọc được.");
                    continue;
                }

                var assetId = $"voice_{scene.Id}_{k + 1}";
                assets.Add(new TimelineAsset
                {
                    Id = assetId,
                    Type = AssetType.Audio,
                    Path = relative,
                    DurationMs = info.DurationMs,
                    Source = new AssetSource { Kind = AssetSourceKind.Manual, Notes = $"{line.Speaker}: {line.Text}" },
                });
                refs.Add((k, assetId));
                durations[k] = info.DurationMs.Value;
                words[k] = VoiceWords.ReadMatching(storyDirectory, relative)?.Words;
                _recordedVoiceLines++;
            }

            if (missing.Count > 0)
            {
                sink.Warning("BUILD_VOICE_MISSING", $"{path}/dialogue",
                    $"Scene '{scene.Id}' chưa có giọng ({string.Join(", ", missing)}); dùng thời lượng ước tính và không có tiếng thoại.");
            }

            return (assets, refs, durations, refs.Count, words);
        }

        private async Task<TimelineVisual?> ResolveVisualAsync(int index, StoryScene scene, string path, int durationMs)
        {
            var clip = AssetConventions.Find(storyDirectory, AssetConventions.ClipsFolder, scene.Id, AssetConventions.VideoExtensions);
            if (clip is not null)
            {
                var info = await ProbeAsync(clip, path, "clip").ConfigureAwait(false);
                if (info is null)
                {
                    return null;
                }

                if (!info.HasVideo)
                {
                    sink.Error("BUILD_VISUAL_INVALID", path, $"Clip '{clip}' không có hình.");
                    return null;
                }

                if (info.DurationMs is { } clipMs && clipMs < durationMs)
                {
                    sink.Warning("BUILD_CLIP_SHORT", path, $"Clip '{clip}' dài {clipMs / 1000.0:0.0}s, ngắn hơn scene ({durationMs / 1000.0:0.0}s); khung cuối sẽ được giữ lại.");
                }

                if (scene.Motion is not null)
                {
                    sink.Warning("BUILD_MOTION_IGNORED", $"{path}/motion", "Motion chỉ áp dụng cho ảnh tĩnh; clip video được phát nguyên bản.");
                }

                var clipId = $"clip_{scene.Id}";
                _sceneAssets.Add(new TimelineAsset
                {
                    Id = clipId,
                    Type = AssetType.Video,
                    Path = clip,
                    DurationMs = info.DurationMs,
                    Source = new AssetSource { Kind = AssetSourceKind.Manual },
                });
                return new TimelineVisual { AssetId = clipId, Fit = VisualFit.Cover };
            }

            var image = AssetConventions.Find(storyDirectory, AssetConventions.ImagesFolder, scene.Id, AssetConventions.ImageExtensions);
            var imageId = $"img_{scene.Id}";
            if (image is null && options.Compose)
            {
                var composition = SceneCompositionBuilder.Build(scene, _library.Root, _brand.Video, sink, path);
                if (composition is null) return null;
                if (owner.SceneComposer is null)
                {
                    sink.Error("BUILD_COMPOSER_MISSING", path, "Không có bộ ghép cảnh.");
                    return null;
                }

                var relative = $"{AssetConventions.CompositesFolder}/{scene.Id}.png";
                try
                {
                    await owner.SceneComposer.GenerateAsync(composition, AssetConventions.ToFullPath(storyDirectory, relative), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    sink.Error("BUILD_COMPOSE_FAILED", path, $"Không ghép được scene '{scene.Id}': {ex.Message}");
                    return null;
                }

                _sceneAssets.Add(new TimelineAsset
                {
                    Id = imageId,
                    Type = AssetType.Image,
                    Path = relative,
                    Source = new AssetSource { Kind = AssetSourceKind.Generated, Notes = "Ghép từ bộ thiết kế studio" },
                });
                return new TimelineVisual { AssetId = imageId, Fit = VisualFit.Cover, Motion = ResolveMotion(index, scene) };
            }

            if (image is null && options.Placeholders)
            {
                var placeholder = await GeneratePlaceholderAsync(scene, path).ConfigureAwait(false);
                if (placeholder is null)
                {
                    return null;
                }

                // Generated at canvas size, so it needs no probe.
                _sceneAssets.Add(new TimelineAsset
                {
                    Id = imageId,
                    Type = AssetType.Image,
                    Path = placeholder,
                    Source = new AssetSource { Kind = AssetSourceKind.Placeholder, Notes = $"Thay bằng {AssetConventions.ImageFile(scene.Id)}" },
                });
                return new TimelineVisual { AssetId = imageId, Fit = VisualFit.Cover, Motion = ResolveMotion(index, scene) };
            }

            if (image is null)
            {
                sink.Error("BUILD_MISSING_VISUAL", path,
                    $"Scene '{scene.Id}' chưa có hình: thêm {AssetConventions.ImageFile(scene.Id)} (hoặc {AssetConventions.ClipsFolder}/{scene.Id}.mp4), hoặc chạy với --placeholders.");
                return null;
            }

            var imageInfo = await ProbeAsync(image, path, "ảnh").ConfigureAwait(false);
            if (imageInfo is null)
            {
                return null;
            }

            if (!imageInfo.HasVideo || imageInfo.Width is not > 0 || imageInfo.Height is not > 0)
            {
                sink.Error("BUILD_VISUAL_INVALID", path, $"Không đọc được kích thước ảnh '{image}'.");
                return null;
            }

            CheckImageSize(image, imageInfo.Width.Value, imageInfo.Height.Value, path);
            _sceneAssets.Add(new TimelineAsset { Id = imageId, Type = AssetType.Image, Path = image, Source = new AssetSource { Kind = AssetSourceKind.Manual } });
            return new TimelineVisual { AssetId = imageId, Fit = VisualFit.Cover, Motion = ResolveMotion(index, scene) };
        }

        /// <summary>Fit for pictures shown whole; the generated plain background stays <see cref="VisualFit.Contain"/> (blurring a flat colour is wasted work).</summary>
        private VisualFit LetterboxFit => _brand.Video.ContainFill == ContainFill.Color ? VisualFit.Contain : VisualFit.ContainBlur;

        private async Task<TimelineVisual?> ResolveLayeredBackgroundAsync(StoryScene scene, string path, int durationMs)
        {
            var presentation = scene.Presentation ?? new ScenePresentation();
            if (presentation.Background is PresentationBackground.Auto or PresentationBackground.Media)
            {
                var media = presentation.BackgroundPath
                    ?? AssetConventions.Find(storyDirectory, AssetConventions.ClipsFolder, scene.Id, AssetConventions.VideoExtensions)
                    ?? AssetConventions.Find(storyDirectory, AssetConventions.ImagesFolder, scene.Id, AssetConventions.ImageExtensions);
                if (media is not null)
                {
                    if (!AssetConventions.IsSafeRelativePath(media))
                    {
                        sink.Error("BUILD_LAYER_PATH", $"{path}/presentation/backgroundPath", "Đường dẫn nền không hợp lệ.");
                        return null;
                    }

                    var extension = Path.GetExtension(media);
                    var isVideo = AssetConventions.VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
                    var isImage = AssetConventions.ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
                    if ((!isVideo && !isImage) || !File.Exists(AssetConventions.ToFullPath(storyDirectory, media)))
                    {
                        sink.Error("BUILD_LAYER_BACKGROUND_MISSING", $"{path}/presentation/backgroundPath", $"Không tìm thấy ảnh hoặc clip nền hợp lệ: '{media}'.");
                        return null;
                    }

                    var info = await ProbeAsync(media, path, "nền").ConfigureAwait(false);
                    if (info is null) return null;
                    if (!info.HasVideo || info.Width is not > 0 || info.Height is not > 0)
                    {
                        sink.Error("BUILD_VISUAL_INVALID", path, $"Không đọc được hình nền '{media}'.");
                        return null;
                    }

                    if (isVideo && info.DurationMs is { } clipMs && clipMs < durationMs)
                    {
                        sink.Warning("BUILD_CLIP_SHORT", path, $"Clip nền '{media}' ngắn hơn scene; khung cuối sẽ được giữ lại.");
                    }

                    var id = $"background_{scene.Id}";
                    _sceneAssets.Add(new TimelineAsset { Id = id, Type = isVideo ? AssetType.Video : AssetType.Image, Path = media, Source = new AssetSource { Kind = AssetSourceKind.Manual } });
                    return new TimelineVisual { AssetId = id, Fit = LetterboxFit };
                }

                if (presentation.Background == PresentationBackground.Media)
                {
                    sink.Error("BUILD_LAYER_BACKGROUND_MISSING", $"{path}/presentation/backgroundPath", "Hãy chọn ảnh hoặc clip làm nền.");
                    return null;
                }
            }

            var backgroundScene = presentation.Background == PresentationBackground.Plain
                ? scene with { BackgroundId = "plain" }
                : scene;
            var background = SceneCompositionBuilder.SelectBackground(backgroundScene, _library.Root, sink, path);
            if (background is null) return null;
            var backgroundId = $"background_{scene.Id}";
            if (background.Path is not null)
            {
                var relative = CopyLibraryFile(background.Path, $"{AssetConventions.LayeredGeneratedFolder}/backgrounds",
                    Path.GetFileNameWithoutExtension(background.Path), path);
                if (relative is null) return null;
                _sceneAssets.Add(new TimelineAsset { Id = backgroundId, Type = AssetType.Image, Path = relative, Source = new AssetSource { Kind = AssetSourceKind.Library } });
                return new TimelineVisual { AssetId = backgroundId, Fit = LetterboxFit };
            }

            if (owner.SceneComposer is null)
            {
                sink.Error("BUILD_COMPOSER_MISSING", path, "Không có bộ tạo nền đơn giản.");
                return null;
            }

            var plain = $"{AssetConventions.LayeredGeneratedFolder}/backgrounds/{scene.Id}.png";
            try
            {
                await owner.SceneComposer.GenerateAsync(
                    new SceneComposition(_brand.Video.Width, _brand.Video.Height, _brand.Video.Background, null, background.FloorFraction, []),
                    AssetConventions.ToFullPath(storyDirectory, plain), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                sink.Error("BUILD_COMPOSE_FAILED", path, $"Không tạo được nền cho scene '{scene.Id}': {ex.Message}");
                return null;
            }

            _sceneAssets.Add(new TimelineAsset { Id = backgroundId, Type = AssetType.Image, Path = plain, Source = new AssetSource { Kind = AssetSourceKind.Generated } });
            return new TimelineVisual { AssetId = backgroundId, Fit = VisualFit.Contain };
        }

        private async Task<IReadOnlyList<TimelineOverlay>> BuildLayersAsync(
            StoryScene scene, string path, ScenePlan plan, List<Caption> captions)
        {
            var presentation = scene.Presentation ?? new ScenePresentation();
            var overlays = new List<TimelineOverlay>();
            var animationMs = _brand.Timing.LayerAnimationMs ?? LayerAnimations.DefaultDurationMs;
            if (scene.Characters.Count > 1)
            {
                sink.Error("BUILD_LAYER_CHARACTERS", $"{path}/characters", "Chế độ nhiều lớp hiện hỗ trợ tối đa một nhân vật Long trong mỗi scene.");
                return overlays;
            }

            if (scene.Characters.Count == 1)
            {
                var beats = presentation.Beats ?? [];
                var duplicate = beats.GroupBy(beat => beat.Line).FirstOrDefault(group => group.Count() > 1);
                if (duplicate is not null)
                {
                    sink.Error("BUILD_LAYER_DUPLICATE_BEAT", $"{path}/presentation/beats", $"Câu {duplicate.Key} có nhiều thiết lập tư thế.");
                    return overlays;
                }

                var overrides = beats.ToDictionary(beat => beat.Line);
                var count = Math.Max(1, scene.Dialogue.Count);
                var starts = new int[count];
                for (var index = 0; index < count; index++)
                {
                    var line = scene.Dialogue.Count == 0 ? 0 : index + 1;
                    overrides.TryGetValue(line, out var beat);
                    starts[index] = beat?.StartMs ?? (index == 0 ? 0 : plan.Lines[index].StartMs);
                    if (starts[index] < 0 || starts[index] >= plan.DurationMs || (index > 0 && starts[index] <= starts[index - 1]))
                    {
                        sink.Error("BUILD_LAYER_BEAT_RANGE", $"{path}/presentation/beats",
                            $"Mốc tư thế câu {line} phải nằm trong scene và sau mốc câu trước (scene dài {plan.DurationMs}ms).");
                        return overlays;
                    }
                }

                double? previousX = null;
                for (var index = 0; index < count; index++)
                {
                    var line = scene.Dialogue.Count == 0 ? 0 : index + 1;
                    overrides.TryGetValue(line, out var beat);
                    var shownBeforeAt = previousX;
                    previousX = null;
                    if (beat?.Visible == false) continue;
                    var character = scene.Characters[0] with
                    {
                        Pose = beat?.Pose ?? scene.Characters[0].Pose,
                        Expression = beat?.Expression ?? scene.Characters[0].Expression,
                        Position = beat?.Position ?? scene.Characters[0].Position,
                    };
                    var layer = SceneCompositionBuilder.SelectCharacter(scene.Camera, character, _library.Root, sink, $"{path}/presentation/beats/{line}");
                    if (layer is null) continue;
                    var kind = layer.IsFace ? "face" : "pose";
                    var stem = Path.GetFileNameWithoutExtension(layer.ImagePath);
                    var assetId = $"layer_{kind}_{stem}";
                    if (_sceneAssets.All(asset => asset.Id != assetId))
                    {
                        var relative = CopyLibraryFile(layer.ImagePath, $"{AssetConventions.LayeredGeneratedFolder}/{kind}", stem, path);
                        if (relative is null) continue;
                        _sceneAssets.Add(new TimelineAsset { Id = assetId, Type = AssetType.Image, Path = relative, Source = new AssetSource { Kind = AssetSourceKind.Library } });
                    }

                    var x = layer.Position switch { StagePosition.Left => 0.05, StagePosition.Right => 0.50, _ => 0.275 };
                    var startMs = starts[index];
                    var endMs = index + 1 < count ? starts[index + 1] : plan.DurationMs;
                    var moveFrom = 0.0;
                    if (beat?.AnimateIn == LayerEntrance.Move)
                    {
                        if (shownBeforeAt is { } before)
                        {
                            moveFrom = before - x;
                        }
                        else
                        {
                            sink.Warning("BUILD_LAYER_ANIMATION", $"{path}/presentation/beats",
                                $"Câu {line}: 'move' cần nhân vật hiện ở câu ngay trước; bỏ qua chuyển động vào.");
                        }
                    }

                    overlays.Add(new TimelineOverlay
                    {
                        AssetId = assetId,
                        StartMs = startMs,
                        EndMs = endMs,
                        X = x,
                        Y = 0.39,
                        Width = 0.45,
                        Height = layer.IsFace ? 0.18 : 0.22,
                        WhiteBackplate = story.Presentation?.WhiteBackplate ?? true,
                        Animation = LayerAnimations.FromPresets(beat?.AnimateIn, beat?.AnimateOut, endMs - startMs, animationMs, moveFrom),
                    });
                    previousX = x;
                }
            }

            var elements = presentation.Elements ?? [];
            for (var index = 0; index < elements.Count; index++)
            {
                var element = elements[index];
                var elementPath = $"{path}/presentation/elements/{index}";
                if (element.Line is { } line && (line < 1 || line > plan.Lines.Count))
                {
                    sink.Error("BUILD_LAYER_LINE", $"{elementPath}/line", "Lớp bổ sung tham chiếu câu thoại không tồn tại.");
                    continue;
                }

                var defaultStart = element.Line is { } lineStart ? plan.Lines[lineStart - 1].StartMs : 0;
                var defaultEnd = element.Line is { } lineEnd && lineEnd < plan.Lines.Count
                    ? plan.Lines[lineEnd].StartMs
                    : plan.DurationMs;
                var start = element.StartMs ?? defaultStart;
                var end = element.EndMs ?? defaultEnd;
                if (start < 0 || start >= end || end > plan.DurationMs)
                {
                    sink.Error("BUILD_LAYER_RANGE", elementPath, $"Thời gian lớp {start}–{end}ms không nằm trong scene ({plan.DurationMs}ms).");
                    continue;
                }

                var elementAnimation = LayerAnimations.FromPresets(
                    element.AnimateIn is LayerEntrance.Move ? null : element.AnimateIn, element.AnimateOut, end - start, animationMs);

                if (element.Text is { } text)
                {
                    var styleId = _brand.Defaults.OnScreenTextStyle;
                    if (!_brand.CaptionStyles.TryGetValue(styleId, out var titleStyle))
                    {
                        sink.Error("BUILD_LAYER_TEXT_STYLE", elementPath, "Không tìm thấy kiểu chữ tiêu đề trong brand.");
                        continue;
                    }

                    var layout = CaptionSplitter.Layout(text, titleStyle.MaxCharsPerLine);
                    if (CaptionSplitter.LineCount(layout) > titleStyle.MaxLines)
                    {
                        sink.Warning("BUILD_TEXT_TOO_LONG", elementPath, $"Chữ trên lớp cần {CaptionSplitter.LineCount(layout)} dòng (tối đa {titleStyle.MaxLines}).");
                    }

                    captions.Add(new Caption
                    {
                        Text = layout,
                        StartMs = start,
                        EndMs = end,
                        StyleId = styleId,
                        Placement = new CaptionPlacement { X = element.X + element.Width / 2, Y = element.Y + element.Height / 2 },
                        Animation = elementAnimation,
                    });
                }
                else if (element.Image is { } image)
                {
                    if (!AssetConventions.IsSafeRelativePath(image)
                        || !AssetConventions.ImageExtensions.Contains(Path.GetExtension(image), StringComparer.OrdinalIgnoreCase)
                        || !File.Exists(AssetConventions.ToFullPath(storyDirectory, image)))
                    {
                        sink.Error("BUILD_LAYER_IMAGE_MISSING", $"{elementPath}/image", $"Không tìm thấy ảnh lớp hợp lệ: '{image}'.");
                        continue;
                    }

                    var info = await ProbeAsync(image, elementPath, "ảnh lớp").ConfigureAwait(false);
                    if (info is null) continue;
                    if (!info.HasVideo || info.Width is not > 0 || info.Height is not > 0)
                    {
                        sink.Error("BUILD_VISUAL_INVALID", elementPath, $"Không đọc được ảnh lớp '{image}'.");
                        continue;
                    }

                    var id = $"layer_element_{scene.Id}_{index}";
                    _sceneAssets.Add(new TimelineAsset { Id = id, Type = AssetType.Image, Path = image, Source = new AssetSource { Kind = AssetSourceKind.Manual } });
                    overlays.Add(new TimelineOverlay
                    {
                        AssetId = id, StartMs = start, EndMs = end,
                        X = element.X, Y = element.Y, Width = element.Width, Height = element.Height,
                        Animation = elementAnimation,
                    });
                }
                else
                {
                    sink.Error("BUILD_LAYER_ELEMENT_TYPE", elementPath, "Lớp bổ sung cần chữ hoặc ảnh.");
                }
            }

            return overlays;
        }

        private void CheckImageSize(string image, int width, int height, string path)
        {
            var canvas = _brand.Video;
            var ratio = (double)width / height / ((double)canvas.Width / canvas.Height);
            if (Math.Abs(ratio - 1) > 0.05)
            {
                sink.Warning("BUILD_IMAGE_ASPECT", path, $"Ảnh '{image}' có kích thước {width}×{height}, không đúng tỉ lệ {canvas.Width}:{canvas.Height}; phần thừa sẽ bị cắt.");
            }

            var upscale = Math.Max((double)canvas.Width / width, (double)canvas.Height / height);
            if (upscale > 1.5)
            {
                sink.Warning("BUILD_IMAGE_LOW_RES", path, $"Ảnh '{image}' ({width}×{height}) sẽ bị phóng to {upscale:0.0}× và có thể bị mờ.");
            }
        }

        private MotionPreset? ResolveMotion(int index, StoryScene scene)
        {
            var cycle = _brand.Defaults.MotionCycle;
            var motionId = scene.Motion ?? (cycle.Count > 0 ? cycle[index % cycle.Count] : null);
            return motionId is not null && _brand.MotionPresets.TryGetValue(motionId, out var preset)
                ? MotionMath.Clamp(preset)
                : null;
        }

        private TimelineTransition? ResolveTransition(int index, int previousMs, int currentMs)
        {
            var scene = story.Scenes[index];
            var transitionId = scene.TransitionIn ?? _brand.Defaults.Transition;
            if (!_brand.Transitions.TryGetValue(transitionId, out var preset) || preset.Type == TransitionType.Cut || preset.DurationMs <= 0)
            {
                return null;
            }

            var limit = Math.Min(Math.Min(previousMs, currentMs) / 2, 3000);
            var duration = Math.Min(preset.DurationMs, limit);
            if (duration < preset.DurationMs)
            {
                sink.Warning("BUILD_TRANSITION_SHORTENED", $"/scenes/{index}/transitionIn",
                    $"Transition '{transitionId}' được rút từ {preset.DurationMs}ms xuống {duration}ms vì scene quá ngắn.");
            }

            return duration > 0 ? new TimelineTransition { Type = preset.Type, DurationMs = duration } : null;
        }

        private async Task<List<AudioClip>> BuildSfxAsync(StoryScene scene, string path, int durationMs)
        {
            var clips = new List<AudioClip>();
            var items = scene.Sfx ?? [];
            for (var k = 0; k < items.Count; k++)
            {
                var cue = items[k];
                var item = _brand.Audio.SfxLibrary.FirstOrDefault(s => s.Id == cue.Id);
                if (item?.File is null)
                {
                    continue;
                }

                var assetId = await EnsureSfxAssetAsync(item, $"{path}/sfx/{k}").ConfigureAwait(false);
                if (assetId is null)
                {
                    continue;
                }

                var at = SceneTiming.ToMs(cue.AtSec);
                if (at >= durationMs)
                {
                    var clamped = Math.Max(0, durationMs - 1);
                    sink.Warning("BUILD_SFX_CLAMPED", $"{path}/sfx/{k}/atSec", $"SFX '{cue.Id}' ở {cue.AtSec:0.##}s nằm ngoài scene ({durationMs / 1000.0:0.0}s); dời về {clamped}ms.");
                    at = clamped;
                }

                clips.Add(new AudioClip
                {
                    AssetId = assetId,
                    StartMs = at,
                    GainDb = Math.Round(Math.Clamp(_brand.Audio.SfxGainDb + (cue.GainDb ?? 0), -60, 20), 2),
                });
            }

            return clips;
        }

        private async Task<string?> EnsureSfxAssetAsync(LibraryItem item, string path)
        {
            var assetId = $"sfx_{item.Id}";
            if (_sfxAssets.Any(a => a.Id == assetId))
            {
                return assetId;
            }

            var relative = CopyLibraryFile(_library.ResolveBrandFile(item.File!), AssetConventions.SfxFolder, item.Id, path);
            if (relative is null)
            {
                return null;
            }

            var info = await ProbeAsync(relative, path, "SFX").ConfigureAwait(false);
            if (info is null)
            {
                return null;
            }

            if (!info.HasAudio)
            {
                sink.Error("BUILD_AUDIO_INVALID", path, $"SFX '{relative}' không có âm thanh.");
                return null;
            }

            _sfxAssets.Add(new TimelineAsset
            {
                Id = assetId,
                Type = AssetType.Audio,
                Path = relative,
                DurationMs = info.DurationMs,
                Source = new AssetSource { Kind = AssetSourceKind.Library, License = item.License, Notes = item.Description },
            });
            return assetId;
        }

        private List<Caption> BuildCaptions(StoryScene scene, string path, ScenePlan plan, IReadOnlyList<SpokenWord>?[] spokenWords)
        {
            var captions = new List<Caption>();
            if (scene.OnScreenText is { } onScreen && _brand.CaptionStyles.TryGetValue(_brand.Defaults.OnScreenTextStyle, out var titleStyle))
            {
                var layout = CaptionSplitter.Layout(onScreen, titleStyle.MaxCharsPerLine);
                if (CaptionSplitter.LineCount(layout) > titleStyle.MaxLines)
                {
                    sink.Warning("BUILD_TEXT_TOO_LONG", $"{path}/onScreenText",
                        $"Chữ trên màn hình cần {CaptionSplitter.LineCount(layout)} dòng (tối đa {titleStyle.MaxLines}); nên rút gọn.");
                }

                captions.Add(new Caption { Text = layout, StartMs = 0, EndMs = plan.DurationMs, StyleId = _brand.Defaults.OnScreenTextStyle });
            }

            if (!_brand.CaptionStyles.TryGetValue(_brand.Defaults.CaptionStyle, out var style))
            {
                return captions;
            }

            for (var k = 0; k < scene.Dialogue.Count; k++)
            {
                var line = scene.Dialogue[k];
                var slot = plan.Lines[k];
                var chunks = CaptionSplitter.Split(line.Caption ?? line.Text, style.MaxCharsPerLine, style.MaxLines);
                if (chunks.Count == 0)
                {
                    continue;
                }

                var lineEnd = k + 1 < plan.Lines.Count ? plan.Lines[k + 1].StartMs : plan.DurationMs;
                var aligned = CaptionAligner.Align(chunks, slot.DurationMs, lineEnd - slot.StartMs, spokenWords[k], textIsSpoken: line.Caption is null);
                var start = slot.StartMs;
                for (var c = 0; c < chunks.Count && start < plan.DurationMs; c++)
                {
                    var end = Math.Min(Math.Max(slot.StartMs + aligned[c].EndMs, start + 1), plan.DurationMs);
                    captions.Add(new Caption
                    {
                        Text = chunks[c],
                        StartMs = start,
                        EndMs = end,
                        StyleId = _brand.Defaults.CaptionStyle,
                        Words = style.HighlightColor is null ? null : KaraokeWords(aligned[c].Words, slot.StartMs, start, end),
                    });
                    start = end;
                }
            }

            return captions;
        }

        /// <summary>Word timings of one caption chunk moved from the voice line onto the scene, kept inside the caption.</summary>
        private static List<CaptionWord>? KaraokeWords(IReadOnlyList<SpokenWord>? words, int offsetMs, int startMs, int endMs) =>
            words?.Select(w =>
            {
                var from = Math.Clamp(offsetMs + w.StartMs, startMs, endMs);
                return new CaptionWord { Text = w.Text, StartMs = from, EndMs = Math.Clamp(offsetMs + w.EndMs, from, endMs) };
            }).ToList();

        private Dictionary<string, TimelineCaptionStyle> BuildCaptionStyles(List<SceneDraft> drafts)
        {
            var styles = new SortedDictionary<string, TimelineCaptionStyle>(StringComparer.Ordinal);
            var used = drafts.SelectMany(d => d.Captions).Select(c => c.StyleId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (var styleId in used)
            {
                var style = _brand.CaptionStyles[styleId];
                var font = _brand.FindFont(style.FontId);
                string? fontAssetId = null;
                if (font is not null)
                {
                    fontAssetId = $"font_{font.Id}";
                    if (_fontAssets.All(a => a.Id != fontAssetId))
                    {
                        var relative = CopyLibraryFile(_library.ResolveBrandFile(font.File), AssetConventions.FontsFolder, font.Id, $"/captionStyles/{styleId}");
                        if (relative is null)
                        {
                            fontAssetId = null;
                        }
                        else
                        {
                            _fontAssets.Add(new TimelineAsset
                            {
                                Id = fontAssetId,
                                Type = AssetType.Font,
                                Path = relative,
                                Source = new AssetSource { Kind = AssetSourceKind.Library, License = font.License },
                            });
                        }
                    }
                }

                styles[styleId] = new TimelineCaptionStyle
                {
                    FontFamily = font?.Family ?? style.FontId,
                    FontAssetId = fontAssetId,
                    SizePx = style.SizePx,
                    Color = style.Color,
                    OutlineColor = style.OutlineColor,
                    OutlinePx = style.OutlinePx,
                    ShadowPx = style.ShadowPx ?? 0,
                    ShadowColor = style.ShadowColor,
                    BackgroundColor = style.BackgroundColor,
                    HighlightColor = style.HighlightColor,
                    Position = style.Position,
                    MarginV = style.MarginV,
                    MarginL = style.MarginL ?? _brand.Video.SafeArea.Left,
                    MarginR = style.MarginR ?? _brand.Video.SafeArea.Right,
                    Uppercase = style.Uppercase ?? false,
                };
            }

            return new Dictionary<string, TimelineCaptionStyle>(styles, StringComparer.Ordinal);
        }

        private async Task<(List<TimelineAsset> Assets, List<MusicCue> Cues)> BuildMusicAsync(int totalMs)
        {
            string? source = null;
            string stem = "music";
            string? license = null;
            var path = "/musicId";
            if (options.MusicFile is { } musicFile)
            {
                source = Path.GetFullPath(musicFile);
                stem = Path.GetFileNameWithoutExtension(source);
                path = "";
                if (!File.Exists(source))
                {
                    sink.Error("BUILD_MUSIC_MISSING", path, $"Không tìm thấy file nhạc '{musicFile}'.");
                    return ([], []);
                }
            }
            else if (story.MusicId is { } musicId && _brand.Audio.MusicLibrary.FirstOrDefault(m => m.Id == musicId) is { File: { } file } item)
            {
                source = _library.ResolveBrandFile(file);
                stem = item.Id;
                license = item.License;
            }

            if (source is null)
            {
                return ([], []);
            }

            var relative = CopyLibraryFile(source, AssetConventions.MusicFolder, stem, path);
            if (relative is null)
            {
                return ([], []);
            }

            var info = await ProbeAsync(relative, path, "nhạc").ConfigureAwait(false);
            if (info is null)
            {
                return ([], []);
            }

            if (!info.HasAudio || info.DurationMs is not > 0)
            {
                sink.Error("BUILD_AUDIO_INVALID", path, $"File nhạc '{relative}' không có âm thanh đọc được.");
                return ([], []);
            }

            var asset = new TimelineAsset
            {
                Id = "music",
                Type = AssetType.Audio,
                Path = relative,
                DurationMs = info.DurationMs,
                Source = new AssetSource { Kind = AssetSourceKind.Library, License = license },
            };
            var cue = new MusicCue
            {
                AssetId = asset.Id,
                StartMs = 0,
                EndMs = totalMs,
                GainDb = Math.Clamp(_brand.Audio.MusicGainDb, -60, 20),
                FadeInMs = _brand.Audio.MusicFadeInMs,
                FadeOutMs = _brand.Audio.MusicFadeOutMs,
                Loop = info.DurationMs < totalMs,
            };
            return ([asset], [cue]);
        }

        private async Task<string?> GeneratePlaceholderAsync(StoryScene scene, string path)
        {
            if (owner.PlaceholderGenerator is null)
            {
                sink.Error("BUILD_MISSING_VISUAL", path, $"Scene '{scene.Id}' chưa có hình và không có bộ tạo placeholder.");
                return null;
            }

            var relative = $"{AssetConventions.PlaceholdersFolder}/{scene.Id}.png";
            try
            {
                await owner.PlaceholderGenerator.GenerateAsync(CreateCard(scene), AssetConventions.ToFullPath(storyDirectory, relative), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MediaProbeException or IOException or InvalidOperationException)
            {
                sink.Error("BUILD_PLACEHOLDER_FAILED", path, $"Không tạo được placeholder cho scene '{scene.Id}': {ex.Message}");
                return null;
            }

            _placeholderScenes.Add(scene.Id);
            return relative;
        }

        private PlaceholderCard CreateCard(StoryScene scene)
        {
            var titleFont = _brand.CaptionStyles.TryGetValue(_brand.Defaults.OnScreenTextStyle, out var titleStyle) ? _brand.FindFont(titleStyle.FontId) : null;
            var captionFont = _brand.CaptionStyles.TryGetValue(_brand.Defaults.CaptionStyle, out var captionStyle) ? _brand.FindFont(captionStyle.FontId) : null;
            var bodyFont = _brand.FindFont("body") ?? captionFont ?? titleFont;
            titleFont ??= bodyFont;

            var details = new List<string>();
            foreach (var appearance in scene.Characters)
            {
                var character = _library.FindCharacter(appearance.CharacterId);
                var name = character?.Name ?? appearance.CharacterId;
                var expression = character?.FindExpression(appearance.Expression)?.Label ?? appearance.Expression;
                var pose = appearance.Pose is { } poseId ? character?.FindPose(poseId)?.Label ?? poseId : null;
                details.Add(pose is null ? $"{name}: {expression}" : $"{name}: {expression} · {pose}");
            }

            return new PlaceholderCard
            {
                Width = _brand.Video.Width,
                Height = _brand.Video.Height,
                Background = _brand.Video.Background,
                AccentColor = BeatColor(scene.Beat),
                InkColor = "#1E1E1E",
                Heading = $"{scene.Id.ToUpperInvariant()} · {scene.Beat.ToString().ToUpperInvariant()}",
                Subheading = $"{ImagePromptBuilder.CameraPhrase(scene.Camera)} · {scene.Location}",
                Body = scene.Action,
                Details = details,
                Footer = $"PLACEHOLDER · thay bằng {AssetConventions.ImageFile(scene.Id)}",
                TitleFontFamily = titleFont?.Family ?? "Arial",
                BodyFontFamily = bodyFont?.Family ?? "Arial",
                FontFiles = new[] { titleFont, bodyFont }
                    .OfType<BrandFont>()
                    .Select(f => _library.ResolveBrandFile(f.File))
                    .Where(File.Exists)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
            };
        }

        private static string BeatColor(Beat beat) => beat switch
        {
            Beat.Hook => "#E63946",
            Beat.Setup => "#2EC4B6",
            Beat.Development => "#2F3E5C",
            Beat.Punchline => "#FF8A3D",
            _ => "#7B2CBF",
        };

        /// <summary>Copies a studio library file into the story's assets so timeline paths stay relative and self-contained.</summary>
        private string? CopyLibraryFile(string source, string folder, string stem, string path)
        {
            if (!File.Exists(source))
            {
                sink.Error("BUILD_FILE_MISSING", path, $"Không tìm thấy file '{source}'.");
                return null;
            }

            var relative = $"{folder}/{AssetConventions.SafeFileName(stem + Path.GetExtension(source), "asset")}";
            var destination = AssetConventions.ToFullPath(storyDirectory, relative);
            if (string.Equals(Path.GetFullPath(source), destination, StringComparison.OrdinalIgnoreCase))
            {
                return relative;
            }

            try
            {
                var from = new FileInfo(source);
                var to = new FileInfo(destination);
                if (!to.Exists || to.Length != from.Length || to.LastWriteTimeUtc != from.LastWriteTimeUtc)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(source, destination, overwrite: true);
                    File.SetLastWriteTimeUtc(destination, from.LastWriteTimeUtc);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                sink.Error("BUILD_COPY_FAILED", path, $"Không chép được '{source}' vào {folder}: {ex.Message}");
                return null;
            }

            return relative;
        }

        private async Task<MediaInfo?> ProbeAsync(string relative, string path, string label)
        {
            try
            {
                return await owner.Probe.ProbeAsync(AssetConventions.ToFullPath(storyDirectory, relative), cancellationToken).ConfigureAwait(false);
            }
            catch (MediaProbeException ex)
            {
                sink.Error("BUILD_PROBE_FAILED", path, $"Không đọc được {label} '{relative}': {ex.Message}");
                return null;
            }
        }
    }

    private IMediaProbe Probe => probe;

    private IPlaceholderImageGenerator? PlaceholderGenerator => placeholderGenerator;

    private ISceneImageComposer? SceneComposer => sceneComposer;
}
