using LongAnimation.Core.Models;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Media;

public sealed class AssSubtitleWriterTests
{
    [Theory]
    [InlineData("#FFFFFF", "&H00FFFFFF")]
    [InlineData("#112233", "&H00332211")]
    [InlineData("#aabbcc", "&H00CCBBAA")]
    [InlineData("#00000080", "&H7F000000")]
    [InlineData("#112233FF", "&H00332211")]
    [InlineData("#11223300", "&HFF332211")]
    [InlineData("112233", "&H00332211")]
    public void Color_HexWithOptionalOpacity_ConvertsToAssTransparency(string hex, string expected)
    {
        Assert.Equal(expected, AssSubtitleWriter.Color(hex));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData("#123456789")]
    public void Color_InvalidHex_Throws(string hex)
    {
        Assert.Throws<FormatException>(() => AssSubtitleWriter.Color(hex));
    }

    [Fact]
    public void OverrideColor_IgnoresOpacity()
    {
        Assert.Equal("&H332211&", AssSubtitleWriter.OverrideColor("#11223380"));
    }

    [Theory]
    [InlineData(0, "0:00:00.00")]
    [InlineData(1234, "0:00:01.23")]
    [InlineData(1235, "0:00:01.24")]
    [InlineData(59999, "0:01:00.00")]
    [InlineData(3723450, "1:02:03.45")]
    [InlineData(-500, "0:00:00.00")]
    public void Time_Milliseconds_FormatsCentiseconds(int milliseconds, string expected)
    {
        Assert.Equal(expected, AssSubtitleWriter.Time(milliseconds));
    }

    [Theory]
    [InlineData("Size lớn,\nfull topping nha!", @"Size lớn,\Nfull topping nha!")]
    [InlineData("dòng 1\r\ndòng 2", @"dòng 1\Ndòng 2")]
    [InlineData(@"{\b1}đậm{\b0}", "(/b1)đậm(/b0)")]
    [InlineData(@"C:\tạm", "C:/tạm")]
    public void Escape_OverrideCharacters_AreNeutralised(string text, string expected)
    {
        Assert.Equal(expected, AssSubtitleWriter.Escape(text));
    }

    [Theory]
    [InlineData(CaptionPosition.Top, 8)]
    [InlineData(CaptionPosition.Center, 5)]
    [InlineData(CaptionPosition.Bottom, 2)]
    public void Alignment_Position_MapsToNumpadAlignment(CaptionPosition position, int expected)
    {
        Assert.Equal(expected, AssSubtitleWriter.Alignment(position));
    }

    [Fact]
    public void StyleLine_OutlinedStyle_UsesOutlineBorder()
    {
        var line = AssSubtitleWriter.StyleLine("main", TestData.TimelineStyle());

        Assert.Equal("Style: main,Be Vietnam Pro ExtraBold,72,&H00FFFFFF,&H00FFFFFF,&H001E1E1E,&H7F000000,0,0,0,0,100,100,0,0,1,6,2,2,64,160,560,1", line);
    }

    [Fact]
    public void StyleLine_BoxedStyle_UsesOpaqueBoxWithPadding()
    {
        var style = TestData.TimelineStyle(CaptionPosition.Center) with { BackgroundColor = "#000000A0", FontFamily = "Be Vietnam, Pro" };

        var line = AssSubtitleWriter.StyleLine("box", style);

        Assert.Equal("Style: box,Be Vietnam  Pro,72,&H00FFFFFF,&H00FFFFFF,&H5F000000,&H7F000000,0,0,0,0,100,100,0,0,3,12,2,5,64,160,560,1", line);
    }

    [Fact]
    public void StyleLine_FractionalSizes_UseInvariantDecimalPoint()
    {
        using var culture = new CultureScope("de-DE");
        var style = TestData.TimelineStyle() with { OutlinePx = 2.5, ShadowPx = 1.25, ShadowColor = null };

        var line = AssSubtitleWriter.StyleLine("main", style);

        Assert.Contains(",1,2.5,1.25,2,", line);
        Assert.Contains(",&H7F000000,", line);
    }

    [Fact]
    public void Write_TestTimeline_ProducesHeaderStyleAndDialogue()
    {
        var ass = AssSubtitleWriter.Write(TestData.Timeline());

        Assert.StartsWith("[Script Info]\n", ass);
        Assert.Contains("PlayResX: 1080\nPlayResY: 1920\n", ass);
        Assert.Contains("ScaledBorderAndShadow: yes\n", ass);
        Assert.Contains("\n[V4+ Styles]\n", ass);
        Assert.Contains("\nStyle: main,", ass);
        Assert.Contains("\n[Events]\n", ass);
        Assert.EndsWith("Dialogue: 0,0:00:00.15,0:00:01.65,main,,0,0,0,,Xin chào\n", ass);
        Assert.DoesNotContain("\r", ass);
    }

    [Fact]
    public void Write_PlacedCaption_UsesCanvasCoordinatesAndEscapesText()
    {
        var timeline = TestData.Timeline();
        var scene = timeline.Scenes[0];
        timeline = timeline with
        {
            Scenes =
            [
                scene with { Captions = [new Caption { Text = "{chữ}", StartMs = 150, EndMs = 1650, StyleId = "main", Placement = new CaptionPlacement { X = 0.25, Y = 0.75 } }] },
            ],
        };

        var ass = AssSubtitleWriter.Write(timeline);

        Assert.Contains(@"{\an5\pos(270,1440)}(chữ)", ass);
    }

    [Fact]
    public void Write_CaptionsAcrossScenes_AreAbsoluteSortedAndUppercasedPerStyle()
    {
        var timeline = TestData.Timeline() with
        {
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>
            {
                ["title"] = TestData.TimelineStyle(CaptionPosition.Top) with { Uppercase = true },
                ["main"] = TestData.TimelineStyle(),
            },
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1") with
                {
                    Captions =
                    [
                        new Caption { Text = "muộn", StartMs = 1500, EndMs = 1900, StyleId = "main" },
                        new Caption { Text = "lương về rồi", StartMs = 100, EndMs = 1900, StyleId = "title" },
                        new Caption { Text = "sớm", StartMs = 100, EndMs = 1400, StyleId = "main" },
                    ],
                },
                TestData.TimelineScene("s2", 2000, 2000, "img_s2") with
                {
                    Captions = [new Caption { Text = "{cảnh 2}", StartMs = 0, EndMs = 1500, StyleId = "main" }],
                },
            ],
        };

        var dialogue = AssSubtitleWriter.Write(timeline)
            .Split('\n')
            .Where(line => line.StartsWith("Dialogue:", StringComparison.Ordinal))
            .ToArray();
        var styles = AssSubtitleWriter.Write(timeline)
            .Split('\n')
            .Where(line => line.StartsWith("Style:", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(
            new[]
            {
                "Dialogue: 0,0:00:00.10,0:00:01.40,main,,0,0,0,,sớm",
                "Dialogue: 0,0:00:00.10,0:00:01.90,title,,0,0,0,,LƯƠNG VỀ RỒI",
                "Dialogue: 0,0:00:01.50,0:00:01.90,main,,0,0,0,,muộn",
                "Dialogue: 0,0:00:02.00,0:00:03.50,main,,0,0,0,,(cảnh 2)",
            },
            dialogue);
        Assert.Equal(new[] { "main", "title" }, styles.Select(s => s.Split(',')[0]["Style: ".Length..]));
        Assert.EndsWith(",8,64,160,560,1", styles[1]);
    }
}
