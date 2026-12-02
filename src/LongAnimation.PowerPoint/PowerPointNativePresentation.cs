using System.Runtime.InteropServices;
using LongAnimation.Core.PowerPoint;

namespace LongAnimation.PowerPoint;

internal sealed class PowerPointNativePresentation
{
    private const float SlideWidth = 540;
    private const float SlideHeight = 960;
    private readonly object _presentation;

    public PowerPointNativePresentation(object application)
    {
        dynamic app = application;
        dynamic presentation = app.Presentations.Add(0);
        try
        {
            presentation.PageSetup.SlideWidth = SlideWidth;
            presentation.PageSetup.SlideHeight = SlideHeight;
            _presentation = presentation;
        }
        catch (Exception failure)
        {
            try { presentation.Saved = -1; presentation.Close(); }
            catch (Exception cleanup)
            {
                throw new InvalidOperationException(
                    $"Không tạo được bài trình chiếu tạm: {failure.Message}. Không đóng được bản tạm: {cleanup.Message}",
                    new AggregateException(failure, cleanup));
            }
            throw;
        }
    }

    public object AddSlide(int index)
    {
        dynamic presentation = _presentation;
        dynamic slide = presentation.Slides.Add(index, 12);
        slide.DisplayMasterShapes = 0;
        slide.FollowMasterBackground = 0;
        slide.Background.Fill.ForeColor.RGB = 0xE7F8FF;
        return slide;
    }

    public static (object Shape, int DurationMs) AddVoice(object slide, string path, int slideIndex, int lineIndex)
    {
        try
        {
            dynamic target = slide;
            dynamic voice = target.Shapes.AddMediaObject2(path, 0, -1, -30, -30, 10, 10);
            if ((int)voice.MediaType != 2 || (int)voice.MediaFormat.Length <= 0)
                throw new InvalidOperationException($"Slide {slideIndex}, câu {lineIndex}: file không phải âm thanh đọc được.");
            return (voice, (int)voice.MediaFormat.Length);
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException(
                $"Slide {slideIndex}, câu {lineIndex}: PowerPoint không đọc được file giọng. Hãy dùng WAV, MP3 hoặc M4A được PowerPoint hỗ trợ.",
                ex);
        }
    }

    public static void PrepareSlide(
        object slide, PowerPointSlidePlan plan, PowerPointNativePlan native,
        IReadOnlyList<string> snapshots, IReadOnlyList<object?> voices, PowerPointSlideFit fit)
    {
        if (snapshots.Count != plan.Snapshots.Count || voices.Count != plan.Lines.Count)
            throw new InvalidOperationException($"Dữ liệu slide {plan.Slide.Index} không nhất quán.");

        dynamic target = slide;
        target.SlideShowTransition.AdvanceOnClick = 0;
        target.SlideShowTransition.AdvanceOnTime = -1;
        target.SlideShowTransition.AdvanceTime = plan.DurationMs / 1000f;
        var pictures = new List<object>(snapshots.Count);
        foreach (var path in snapshots)
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new InvalidOperationException($"Slide {plan.Slide.Index}: PowerPoint không tạo được ảnh trạng thái.");
            pictures.Add((object)target.Shapes.AddPicture(path, 0, -1,
                (float)(fit.X * SlideWidth), (float)(fit.Y * SlideHeight),
                (float)(fit.NormalizedWidth * SlideWidth), (float)(fit.NormalizedHeight * SlideHeight)));
        }

        var captions = native.Captions.Select(caption => AddCaption(slide, caption.Text)).ToArray();
        dynamic sequence = target.TimeLine.MainSequence;
        foreach (var cue in native.Cues)
        {
            object shape = cue.Kind switch
            {
                PowerPointNativeCueKind.ShowSnapshot => pictures[cue.Index],
                PowerPointNativeCueKind.StartVoice => voices[cue.Index]
                    ?? throw new InvalidOperationException($"Slide {plan.Slide.Index}: thiếu file giọng đã chuẩn bị."),
                PowerPointNativeCueKind.ShowCaption or PowerPointNativeCueKind.HideCaption => captions[cue.Index],
                _ => throw new InvalidOperationException("Mốc PowerPoint không được hỗ trợ."),
            };
            var effectId = cue.Kind == PowerPointNativeCueKind.StartVoice ? 83 : 1;
            dynamic effect = sequence.AddEffect((dynamic)shape, effectId, 0, 2);
            if (cue.Kind == PowerPointNativeCueKind.HideCaption) effect.Exit = -1;
            if (effectId == 1) effect.Timing.Duration = 0;
            effect.Timing.TriggerDelayTime = cue.AtMs / 1000f;
        }
    }

    public void StartVideo(string presentationPath, string videoPath, int height, int fps)
    {
        dynamic presentation = _presentation;
        presentation.SaveAs(presentationPath, 24);
        presentation.CreateVideo(videoPath, true, 4, height, fps, 85);
    }

    public int VideoStatus
    {
        get
        {
            dynamic presentation = _presentation;
            return (int)presentation.CreateVideoStatus;
        }
    }

    public void Close()
    {
        dynamic presentation = _presentation;
        presentation.Saved = -1;
        presentation.Close();
    }

    private static object AddCaption(object slide, string text)
    {
        dynamic target = slide;
        dynamic shape = target.Shapes.AddTextbox(1, 27, 820, 486, 100);
        shape.Line.Visible = 0;
        shape.Fill.Visible = -1;
        shape.Fill.ForeColor.RGB = 0;
        shape.Fill.Transparency = 0.25f;
        dynamic frame = shape.TextFrame2;
        frame.WordWrap = -1;
        frame.AutoSize = 2;
        frame.VerticalAnchor = 3;
        frame.MarginLeft = 8;
        frame.MarginRight = 8;
        frame.MarginTop = 4;
        frame.MarginBottom = 4;
        frame.TextRange.Text = text.Replace('\n', '\r');
        frame.TextRange.Font.Name = "Arial";
        frame.TextRange.Font.Size = 36;
        frame.TextRange.Font.Fill.ForeColor.RGB = 0xFFFFFF;
        frame.TextRange.ParagraphFormat.Alignment = 2;
        return shape;
    }
}
