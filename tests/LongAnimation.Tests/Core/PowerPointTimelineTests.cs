using System.IO.Compression;
using System.Buffers.Binary;
using System.Xml.Linq;
using LongAnimation.Core.Models;
using LongAnimation.Core.PowerPoint;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Core;

public sealed class PowerPointTimelineTests
{
    [Fact]
    public void Metadata_RoundTripsUnicodeAndRejectsFutureOrMalformedVersions()
    {
        var settings = new PowerPointSlideSettings
        {
            MinimumDurationMs = 5000,
            Captions = true,
            Lines = [new PowerPointLine { Text = "Long chào bạn!", AudioPath = @"voice\câu 1.wav" }],
        };
        var parsed = PowerPointMetadata.ReadSlide(PowerPointMetadata.WriteSlide(settings));
        Assert.Equal(settings.MinimumDurationMs, parsed.MinimumDurationMs);
        Assert.Equal(settings.Lines[0], parsed.Lines[0]);
        var shape = new PowerPointShapeSettings { Role = PowerPointLayerRole.Character, StartLine = 2, EndMs = 2500 };
        Assert.Equal(shape, PowerPointMetadata.ReadShape(PowerPointMetadata.WriteShape(shape)));
        Assert.Null(PowerPointMetadata.ReadShape(""));
        Assert.Throws<InvalidOperationException>(() => PowerPointMetadata.ReadSlide("{\"version\":2}"));
        Assert.Throws<InvalidOperationException>(() => PowerPointMetadata.ReadSlide("{\"version\":\"1\"}"));
        Assert.Throws<InvalidOperationException>(() => PowerPointMetadata.ReadSlide("{\"version\":1,\"unknown\":true}"));
        Assert.Throws<InvalidOperationException>(() => PowerPointMetadata.WriteShape(shape with { StartMs = 0 }));
    }

    [Fact]
    public void Plan_AlignsMultipleLayersToMeasuredLinesAndKeepsSlideMinimum()
    {
        var slide = new PowerPointSlide(1, "Một", new PowerPointSlideSettings
        {
            Lines =
            [
                new PowerPointLine { Text = "Câu thứ nhất" },
                new PowerPointLine { Text = "Câu thứ hai" },
            ],
        },
        [
            new PowerPointShape(10, "Pose 1", new PowerPointShapeSettings { EndLine = 2 }),
            new PowerPointShape(11, "Pose 2", new PowerPointShapeSettings { StartLine = 2 }),
            new PowerPointShape(12, "Đạo cụ", new PowerPointShapeSettings { StartMs = 500, EndMs = 2000 }),
        ]);
        var plan = Assert.Single(PowerPointTimelinePlanner.Plan([slide], [[1000, 1500]], 15));
        Assert.Equal(4000, plan.DurationMs);
        Assert.Equal(new[] { 150, 1350 }, plan.Lines.Select(line => line.StartMs));
        Assert.Equal(new[] { 0, 500, 1350, 2000 }, plan.Snapshots.Select(state => state.StartMs));
        Assert.True(plan.Snapshots[0].Visibility[10]);
        Assert.False(plan.Snapshots[0].Visibility[11]);
        Assert.False(plan.Snapshots[0].Visibility[12]);
        Assert.True(plan.Snapshots[1].Visibility[12]);
        Assert.False(plan.Snapshots[2].Visibility[10]);
        Assert.True(plan.Snapshots[2].Visibility[11]);
        Assert.False(plan.Snapshots[3].Visibility[12]);
    }

    [Fact]
    public void Plan_RejectsMissingLineOutOfRangeCueAndSubframeStates()
    {
        var settings = new PowerPointSlideSettings { MinimumDurationMs = 1000 };
        PowerPointSlide Slide(PowerPointShapeSettings shape) =>
            new(1, "Slide", settings, [new PowerPointShape(2, "Hình", shape)]);
        Assert.Contains("không có câu", Assert.Throws<InvalidOperationException>(() =>
            PowerPointTimelinePlanner.Plan([Slide(new PowerPointShapeSettings { StartLine = 1 })], [[]], 15)).Message);
        Assert.Contains("nằm ngoài", Assert.Throws<InvalidOperationException>(() =>
            PowerPointTimelinePlanner.Plan([Slide(new PowerPointShapeSettings { StartMs = 1000 })], [[]], 15)).Message);
        Assert.Contains("quá gần", Assert.Throws<InvalidOperationException>(() =>
            PowerPointTimelinePlanner.Plan([Slide(new PowerPointShapeSettings { StartMs = 20 })], [[]], 15)).Message);
        Assert.Contains("quá gần", Assert.Throws<InvalidOperationException>(() =>
            PowerPointTimelinePlanner.Plan([Slide(new PowerPointShapeSettings { StartMs = 40 })], [[]], 15)).Message);
        Assert.Contains("quá gần", Assert.Throws<InvalidOperationException>(() =>
            PowerPointTimelinePlanner.Plan([Slide(new PowerPointShapeSettings { StartMs = 66 })], [[]], 15)).Message);
        Assert.Equal(2, Assert.Single(PowerPointTimelinePlanner.Plan(
            [Slide(new PowerPointShapeSettings { StartMs = 67 })], [[]], 15)).Snapshots.Count);
        Assert.Throws<InvalidOperationException>(() =>
            PowerPointTimelinePlanner.Plan([Slide(new PowerPointShapeSettings())], [[int.MaxValue]], 15));
    }

    [Fact]
    public void NativePlan_UsesAbsoluteSlideTimesForVoicesSnapshotsAndSplitCaptions()
    {
        var slide = new PowerPointSlide(1, "Một", new PowerPointSlideSettings
        {
            MinimumDurationMs = 5000,
            Captions = true,
            Lines =
            [
                new PowerPointLine { Text = "Đây là một câu thoại khá dài cần chia thành nhiều phần để phụ đề dễ đọc trên video dọc." },
                new PowerPointLine { Text = "Câu thứ hai" },
            ],
        }, [new PowerPointShape(3, "Long", new PowerPointShapeSettings { StartLine = 2 })]);
        var plan = Assert.Single(PowerPointTimelinePlanner.Plan([slide], [[3000, 1000]], 15));
        var native = PowerPointNativePlanner.Plan(plan, [true, false], 15);
        Assert.True(native.Captions.Count >= 3);
        Assert.Equal(150, native.Captions[0].StartMs);
        Assert.Equal(3150, native.Captions[^2].EndMs);
        Assert.Equal((3350, 4350), (native.Captions[^1].StartMs, native.Captions[^1].EndMs));
        Assert.Equal(new PowerPointNativeCue(150, PowerPointNativeCueKind.StartVoice, 0),
            Assert.Single(native.Cues, cue => cue.Kind == PowerPointNativeCueKind.StartVoice));
        Assert.Equal(new PowerPointNativeCue(3350, PowerPointNativeCueKind.ShowSnapshot, 1),
            Assert.Single(native.Cues, cue => cue.Kind == PowerPointNativeCueKind.ShowSnapshot));
        Assert.Equal(native.Cues.OrderBy(cue => cue.AtMs).ThenBy(cue => cue.Kind), native.Cues);
        for (var i = 0; i < native.Captions.Count; i++)
        {
            Assert.Contains(new PowerPointNativeCue(native.Captions[i].StartMs, PowerPointNativeCueKind.ShowCaption, i), native.Cues);
            Assert.Contains(new PowerPointNativeCue(native.Captions[i].EndMs, PowerPointNativeCueKind.HideCaption, i), native.Cues);
        }
    }

    [Fact]
    public void NativePlan_RejectsCaptionsTooShortToDisplayAndMismatchedVoiceData()
    {
        var slide = new PowerPointSlide(1, "Một", new PowerPointSlideSettings
        {
            Captions = true,
            Lines = [new PowerPointLine { Text = "Một câu thoại rất dài không thể hiển thị trong một khoảng thời gian quá ngắn như thế này." }],
        }, []);
        var plan = Assert.Single(PowerPointTimelinePlanner.Plan([slide], [[80]], 15));
        Assert.Contains("phụ đề quá dài", Assert.Throws<InvalidOperationException>(() =>
            PowerPointNativePlanner.Plan(plan, [true], 15)).Message);
        Assert.Throws<InvalidOperationException>(() => PowerPointNativePlanner.Plan(plan, [], 15));
    }

    [Fact]
    public void NativeVideoValidation_RequiresCompleteMp4Boxes()
    {
        using var temp = new TempDirectory("ppt-video");
        var valid = temp.Combine("valid.mp4");
        using (var stream = File.Create(valid))
        {
            WriteBox(stream, "ftyp", [0, 0, 0, 0]);
            WriteBox(stream, "mdat", [1, 2, 3]);
            WriteBox(stream, "moov", [4]);
        }
        PowerPointVideoFile.Validate(valid);
        var truncated = temp.Combine("truncated.mp4");
        File.WriteAllBytes(truncated, File.ReadAllBytes(valid)[..^1]);
        Assert.Throws<InvalidDataException>(() => PowerPointVideoFile.Validate(truncated));
        var missing = temp.Combine("missing.mp4");
        using (var stream = File.Create(missing)) WriteBox(stream, "ftyp", [0, 0, 0, 0]);
        Assert.Throws<InvalidDataException>(() => PowerPointVideoFile.Validate(missing));
    }

    [Fact]
    public void Build_PreservesSceneTimingAudioAndLandscapeContainWithoutCropping()
    {
        var slide = new PowerPointSlide(1, "Ngang", new PowerPointSlideSettings
        {
            MinimumDurationMs = 3000,
            Captions = true,
            Lines = [new PowerPointLine { Text = "Xin chào" }],
        }, [new PowerPointShape(2, "Long", new PowerPointShapeSettings { StartMs = 1000 })]);
        var plan = Assert.Single(PowerPointTimelinePlanner.Plan([slide], [[1200]], 15));
        var prepared = new PowerPointPreparedSlide(plan, ["a.png", "b.png"], [new PowerPointVoice("voice.wav", 1200)]);
        var timeline = PowerPointTimelineBuilder.Build("example", "Ví dụ", 270, 480, 15, 960, 540, [prepared]);
        var scene = Assert.Single(timeline.Scenes);
        Assert.Equal(VisualFit.Contain, scene.Visual.Fit);
        Assert.Equal(150, Assert.Single(scene.Voice).StartMs);
        Assert.Equal((150, 1350), (Assert.Single(scene.Captions).StartMs, scene.Captions[0].EndMs));
        var overlay = Assert.Single(scene.Overlays!);
        Assert.Equal((1000, 3000), (overlay.StartMs, overlay.EndMs));
        Assert.Equal(1, overlay.Width, 6);
        Assert.InRange(overlay.Y, 0.34, 0.35);
        Assert.InRange(overlay.Height, 0.31, 0.32);
        Assert.Equal(15, timeline.Canvas.Fps);
        Assert.Equal(3000, timeline.DurationMs);
        Assert.Equal(152, PowerPointTimelineBuilder.Fit(960, 540, 270, 480).Height);
    }

    [Fact]
    public void PackageSnapshot_UsesSlideRelationshipsAndOnlyChangesTopLevelShapeVisibility()
    {
        using var temp = new TempDirectory("pptx-snapshot");
        var source = CreatePackage(temp);
        var original = File.ReadAllBytes(source);
        var destination = temp.Combine("snapshot.pptx");
        PowerPointPackageSnapshot.Create(source, destination, 1, new Dictionary<int, bool> { [7] = false, [9] = true });
        Assert.Equal(original, File.ReadAllBytes(source));
        using var archive = ZipFile.OpenRead(destination);
        var target = ReadPart(archive, "ppt/slides/slide2.xml");
        var p = XNamespace.Get("http://schemas.openxmlformats.org/presentationml/2006/main");
        var properties = target.Descendants(p + "cNvPr").ToDictionary(node => (int)node.Attribute("id")!);
        Assert.Equal("1", (string?)properties[7].Attribute("hidden"));
        Assert.Equal("1", (string?)properties[8].Attribute("hidden"));
        Assert.Null(properties[9].Attribute("hidden"));
        var other = ReadPart(archive, "ppt/slides/slide1.xml");
        Assert.Null(other.Descendants(p + "cNvPr").Single().Attribute("hidden"));
    }

    [Fact]
    public void PackageSnapshot_RejectsMissingShapesAndNeverOverwritesAnExistingFile()
    {
        using var temp = new TempDirectory("pptx-invalid");
        var source = CreatePackage(temp);
        var failed = temp.Combine("failed.pptx");
        Assert.Throws<InvalidDataException>(() =>
            PowerPointPackageSnapshot.Create(source, failed, 1, new Dictionary<int, bool> { [99] = false }));
        Assert.False(File.Exists(failed));
        var existing = temp.WriteText("existing.pptx", "keep");
        Assert.Throws<IOException>(() =>
            PowerPointPackageSnapshot.Create(source, existing, 1, new Dictionary<int, bool>()));
        Assert.Equal("keep", File.ReadAllText(existing));
    }

    private static string CreatePackage(TempDirectory temp)
    {
        var path = temp.Combine("source.pptx");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(archive, "ppt/presentation.xml",
            """<p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><p:sldIdLst><p:sldId r:id="r2"/><p:sldId r:id="r1"/></p:sldIdLst></p:presentation>""");
        Add(archive, "ppt/_rels/presentation.xml.rels",
            """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide" Target="slides/slide1.xml"/><Relationship Id="r2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide" Target="slides/slide2.xml"/></Relationships>""");
        Add(archive, "ppt/slides/slide1.xml",
            """<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"><p:cSld><p:spTree><p:sp><p:nvSpPr><p:cNvPr id="1" name="other"/></p:nvSpPr></p:sp></p:spTree></p:cSld></p:sld>""");
        Add(archive, "ppt/slides/slide2.xml",
            """<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"><p:cSld><p:spTree><p:grpSp><p:nvGrpSpPr><p:cNvPr id="7" name="group"/></p:nvGrpSpPr><p:sp><p:nvSpPr><p:cNvPr id="8" name="child" hidden="1"/></p:nvSpPr></p:sp></p:grpSp><p:pic><p:nvPicPr><p:cNvPr id="9" name="image" hidden="1"/></p:nvPicPr></p:pic></p:spTree></p:cSld></p:sld>""");
        return path;
    }

    private static void Add(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(content);
    }

    private static void WriteBox(Stream stream, string name, byte[] payload)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, checked((uint)(payload.Length + 8)));
        stream.Write(size);
        stream.Write(System.Text.Encoding.ASCII.GetBytes(name));
        stream.Write(payload);
    }

    private static XDocument ReadPart(ZipArchive archive, string name)
    {
        using var stream = archive.GetEntry(name)!.Open();
        return XDocument.Load(stream);
    }
}
