using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace LongAnimation.Core.PowerPoint;

/// <summary>Creates a disposable PPTX copy with selected top-level shapes shown or hidden.</summary>
public static class PowerPointPackageSnapshot
{
    private static readonly XNamespace Presentation = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static void Create(
        string sourcePath, string destinationPath, int slideIndex, IReadOnlyDictionary<int, bool> visibility)
    {
        if (slideIndex < 1) throw new ArgumentOutOfRangeException(nameof(slideIndex));
        File.Copy(sourcePath, destinationPath, overwrite: false);
        try
        {
            if (visibility.Count == 0) return;
            using var archive = ZipFile.Open(destinationPath, ZipArchiveMode.Update);
            var part = FindSlidePart(archive, slideIndex);
            var entry = archive.GetEntry(part) ?? throw new InvalidDataException($"Không tìm thấy nội dung slide {slideIndex}.");
            var document = ReadXml(entry);
            var tree = document.Root?.Element(Presentation + "cSld")?.Element(Presentation + "spTree")
                ?? throw new InvalidDataException($"Slide {slideIndex} không có danh sách hình hợp lệ.");
            var nodes = new Dictionary<int, XElement>();
            foreach (var shape in tree.Elements())
            {
                var properties = shape.Elements()
                    .FirstOrDefault(element => element.Name.Namespace == Presentation
                        && element.Name.LocalName.StartsWith("nv", StringComparison.Ordinal))
                    ?.Element(Presentation + "cNvPr");
                if (properties is null) continue;
                var idText = (string?)properties.Attribute("id");
                if (int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    && !nodes.TryAdd(id, properties))
                    throw new InvalidDataException($"Slide {slideIndex} có ID hình trùng nhau: {id}.");
            }

            foreach (var (id, visible) in visibility)
            {
                if (!nodes.TryGetValue(id, out var properties))
                    throw new InvalidDataException($"Slide {slideIndex}: không tìm thấy hình cấp cao nhất với ID {id}.");
                properties.SetAttributeValue("hidden", visible ? null : "1");
            }

            entry.Delete();
            var replacement = archive.CreateEntry(part, CompressionLevel.Optimal);
            using var stream = replacement.Open();
            using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false) });
            document.Save(writer);
        }
        catch (Exception failure)
        {
            try { File.Delete(destinationPath); }
            catch (Exception cleanup)
            {
                throw new IOException(
                    $"Không tạo được ảnh trạng thái slide: {failure.Message}. Không xóa được file tạm '{destinationPath}': {cleanup.Message}",
                    new AggregateException(failure, cleanup));
            }
            throw;
        }
    }

    private static string FindSlidePart(ZipArchive archive, int slideIndex)
    {
        var presentationEntry = archive.GetEntry("ppt/presentation.xml")
            ?? throw new InvalidDataException("Không tìm thấy danh sách slide trong PPTX.");
        var relationsEntry = archive.GetEntry("ppt/_rels/presentation.xml.rels")
            ?? throw new InvalidDataException("Không tìm thấy liên kết slide trong PPTX.");
        var presentation = ReadXml(presentationEntry);
        var relations = ReadXml(relationsEntry);
        var slideIds = presentation.Root?.Element(Presentation + "sldIdLst")?.Elements(Presentation + "sldId").ToArray() ?? [];
        if (slideIndex > slideIds.Length) throw new InvalidDataException($"Không tìm thấy slide {slideIndex} trong PPTX.");
        var relationId = (string?)slideIds[slideIndex - 1].Attribute(OfficeRelationships + "id")
            ?? throw new InvalidDataException($"Slide {slideIndex} thiếu liên kết nội dung.");
        var relation = relations.Root?.Elements(PackageRelationships + "Relationship")
            .SingleOrDefault(element => (string?)element.Attribute("Id") == relationId)
            ?? throw new InvalidDataException($"Slide {slideIndex} có liên kết nội dung không hợp lệ.");
        var type = (string?)relation.Attribute("Type");
        var target = (string?)relation.Attribute("Target");
        if (type is null || !type.EndsWith("/slide", StringComparison.Ordinal)
            || string.IsNullOrEmpty(target)
            || string.Equals((string?)relation.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Slide {slideIndex} có liên kết nội dung không được hỗ trợ.");
        var uri = new Uri(new Uri("http://powerpoint.local/ppt/presentation.xml"), target);
        var path = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (!string.Equals(uri.Host, "powerpoint.local", StringComparison.Ordinal)
            || !path.StartsWith("ppt/slides/", StringComparison.Ordinal)
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException($"Đường dẫn nội dung slide {slideIndex} không hợp lệ.");
        return path;
    }

    private static XDocument ReadXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 32_000_000,
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }
}
