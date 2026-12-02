using System.Runtime.InteropServices;
using LongAnimation.Core.PowerPoint;

namespace LongAnimation.PowerPoint;

internal sealed record PowerPointSelection(object Presentation, object Slide, int SlideId, int SlideIndex, string PresentationName);
internal sealed record SelectedShape(object Shape, int Id, string Name);
internal sealed record CapturedPresentation(
    string Name, string? Directory, double SlideWidth, double SlideHeight,
    IReadOnlyList<PowerPointSlide> Slides, IReadOnlyList<string> Warnings);

internal static class PowerPointHost
{
    public static PowerPointSelection CurrentSlide(object application)
    {
        dynamic app = application;
        if ((int)app.Presentations.Count == 0) throw new InvalidOperationException("Hãy mở một bài trình chiếu trong PowerPoint.");
        dynamic presentation = app.ActivePresentation;
        dynamic slide = app.ActiveWindow.View.Slide;
        return new PowerPointSelection(presentation, slide, (int)slide.SlideID, (int)slide.SlideIndex, (string)presentation.Name);
    }

    public static void CheckSelection(object application, PowerPointSelection expected)
    {
        var current = CurrentSlide(application);
        if (!SameComObject(current.Presentation, expected.Presentation) || current.SlideId != expected.SlideId)
            throw new InvalidOperationException("Slide đang chọn đã thay đổi. Hãy nạp lại slide trước khi lưu.");
    }

    public static SelectedShape CurrentShape(object application, PowerPointSelection slide)
    {
        CheckSelection(application, slide);
        dynamic app = application;
        dynamic selection = app.ActiveWindow.Selection;
        if ((int)selection.Type is not (2 or 3) || (int)selection.ShapeRange.Count != 1)
            throw new InvalidOperationException("Hãy chọn đúng một hình, chữ hoặc nhóm trên slide.");
        dynamic shape = selection.ShapeRange.Item(1);
        var id = (int)shape.Id;
        dynamic selectedSlide = slide.Slide;
        var found = false;
        for (var i = 1; i <= (int)selectedSlide.Shapes.Count; i++)
        {
            if ((int)selectedSlide.Shapes.Item(i).Id == id)
            {
                found = true;
                break;
            }
        }

        if (!found)
            throw new InvalidOperationException("Hãy chọn cả nhóm thay vì một hình bên trong nhóm.");
        return new SelectedShape(shape, id, (string)shape.Name);
    }

    public static PowerPointSlideSettings ReadSlide(object slide) =>
        PowerPointMetadata.ReadSlide(ReadTag(slide, PowerPointMetadata.SlideTag));

    public static PowerPointShapeSettings? ReadShape(object shape) =>
        PowerPointMetadata.ReadShape(ReadTag(shape, PowerPointMetadata.ShapeTag));

    public static void WriteSlide(object slide, PowerPointSlideSettings settings) =>
        WriteTag(slide, PowerPointMetadata.SlideTag, PowerPointMetadata.WriteSlide(settings));

    public static void WriteShape(object shape, PowerPointShapeSettings settings) =>
        WriteTag(shape, PowerPointMetadata.ShapeTag, PowerPointMetadata.WriteShape(settings));

    public static void ClearShape(object shape)
    {
        dynamic item = shape;
        item.Tags.Delete(PowerPointMetadata.ShapeTag);
    }

    public static CapturedPresentation Capture(object presentation)
    {
        dynamic deck = presentation;
        var count = (int)deck.Slides.Count;
        if (count is < 1 or > PowerPointTimelinePlanner.MaxSlides)
            throw new InvalidOperationException($"Bài trình chiếu cần từ 1 đến {PowerPointTimelinePlanner.MaxSlides} slide.");
        var slides = new List<PowerPointSlide>(count);
        var warnings = new List<string>();
        for (var i = 1; i <= count; i++)
        {
            dynamic slide = deck.Slides.Item(i);
            var settings = ReadSlide(slide);
            var shapes = new List<PowerPointShape>();
            for (var j = 1; j <= (int)slide.Shapes.Count; j++)
            {
                dynamic shape = slide.Shapes.Item(j);
                CheckShape(shape, i, nested: false);
                var layer = ReadShape(shape);
                if (layer is not null) shapes.Add(new PowerPointShape((int)shape.Id, (string)shape.Name, layer));
            }

            CheckInheritedShapes(slide.Master.Shapes, i);
            CheckInheritedShapes(slide.CustomLayout.Shapes, i);
            if ((int)slide.TimeLine.MainSequence.Count > 0 || (int)slide.TimeLine.InteractiveSequences.Count > 0)
                warnings.Add($"Slide {i}: hiệu ứng animation PowerPoint không được xuất; chỉ áp dụng mốc của Long Animation.");
            if ((int)slide.SlideShowTransition.EntryEffect != 0)
                warnings.Add($"Slide {i}: chuyển cảnh PowerPoint không được xuất; các slide chuyển bằng hard cut.");
            if ((int)slide.SlideShowTransition.Hidden != 0)
                warnings.Add($"Slide {i}: slide đang ẩn trong PowerPoint vẫn được đưa vào video.");
            slides.Add(new PowerPointSlide(i, (string)slide.Name, settings, shapes));
        }

        var directory = (string)deck.Path;
        return new CapturedPresentation(
            (string)deck.Name, string.IsNullOrWhiteSpace(directory) ? null : directory,
            Convert.ToDouble(deck.PageSetup.SlideWidth), Convert.ToDouble(deck.PageSetup.SlideHeight), slides, warnings);
    }

    public static void SaveCopy(object presentation, string path)
    {
        dynamic deck = presentation;
        deck.SaveCopyAs(path, 24);
    }

    public static void ExportSlide(object application, string path, int slideIndex, string png, int width, int height)
    {
        dynamic app = application;
        dynamic copy = app.Presentations.Open(path, -1, 0, 0);
        try
        {
            copy.Slides.Item(slideIndex).Export(png, "PNG", width, height);
        }
        catch (Exception failure)
        {
            try { copy.Close(); }
            catch (Exception cleanup)
            {
                throw new InvalidOperationException(
                    $"Không xuất được slide {slideIndex}: {failure.Message}. Không đóng được bản tạm: {cleanup.Message}",
                    new AggregateException(failure, cleanup));
            }
            throw;
        }
        copy.Close();
    }

    private static void CheckShape(dynamic shape, int slideIndex, bool nested)
    {
        var name = (string)shape.Name;
        var type = (int)shape.Type;
        if (type is 7 or 10 or 11 or 12 or 16 or 26 or 27 or 29 or 31)
            throw new InvalidOperationException(
                $"Slide {slideIndex}, hình '{name}': video/âm thanh nhúng, đối tượng OLE, nội dung liên kết và add-in không được hỗ trợ khi xuất.");
        if (nested && !string.IsNullOrEmpty(ReadTag((object)shape, PowerPointMetadata.ShapeTag)))
            throw new InvalidOperationException(
                $"Slide {slideIndex}, hình '{name}': hình có mốc đang nằm trong nhóm. Hãy bỏ mốc của hình con và gắn mốc cho cả nhóm.");
        if (type == 6)
        {
            for (var i = 1; i <= (int)shape.GroupItems.Count; i++)
                CheckShape(shape.GroupItems.Item(i), slideIndex, nested: true);
        }
    }

    private static void CheckInheritedShapes(dynamic shapes, int slideIndex)
    {
        for (var i = 1; i <= (int)shapes.Count; i++)
            CheckShape(shapes.Item(i), slideIndex, nested: true);
    }

    private static string ReadTag(object item, string name)
    {
        dynamic value = item;
        return (string)value.Tags.Item(name);
    }

    private static void WriteTag(object item, string name, string value)
    {
        dynamic target = item;
        target.Tags.Add(name, value);
    }

    private static bool SameComObject(object left, object right)
    {
        var first = Marshal.GetIUnknownForObject(left);
        var second = Marshal.GetIUnknownForObject(right);
        try { return first == second; }
        finally { Marshal.Release(first); Marshal.Release(second); }
    }
}
