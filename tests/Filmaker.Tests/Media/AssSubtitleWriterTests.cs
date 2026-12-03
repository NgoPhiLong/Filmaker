using Filmaker.Core.Models;
using Filmaker.Media;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Media;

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
    public void Write_AnimatedCaption_SplitsAtKeyframesAndSamplesEasedStretches()
    {
        var dialogue = AssSubtitleWriter.Write(TestData.AnimatedTimeline()).Split('\n')
            .Where(line => line.StartsWith("Dialogue:", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(19, dialogue.Count);
        Assert.Equal(@"Dialogue: 0,0:00:00.15,0:00:00.19,main,,0,0,0,,{\an5\pos(540,384)\fscx60\fscy60\t(\fscx68.42\fscy68.42)\fade(255,227,227,0,40,40,40)}Xin chào", dialogue[0]);
        Assert.Equal(@"Dialogue: 0,0:00:00.50,0:00:01.30,main,,0,0,0,,{\an5\pos(540,384)}Xin chào", dialogue[9]);
        Assert.Equal(@"Dialogue: 0,0:00:01.61,0:00:01.65,main,,0,0,0,,{\an5\move(540,505,540,538)\fade(227,255,255,0,40,40,40)}Xin chào", dialogue[^1]);
        var times = dialogue.Select(line => line.Split(',')).Select(fields => (Start: fields[1], End: fields[2])).ToList();
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start));
    }

    [Fact]
    public void AnimatedEvents_LinearStretchesStayWholeAndHiddenStretchesAreDropped()
    {
        var animation = new LayerAnimation { X = TestData.Keys("0:0.1|1000:0"), Opacity = TestData.Keys("500:0|1000:1") };

        var events = AssSubtitleWriter.AnimatedEvents(animation, 0, 1500, 100, 100, 1000, 1000).ToList();

        Assert.Equal(
            [
                (500, 1000, @"\an5\move(150,100,100,100)\fade(255,0,0,0,500,500,500)"),
                (1000, 1500, @"\an5\pos(100,100)"),
            ],
            events);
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

    [Fact]
    public void Write_HighlightStyleWithWords_SweepsEachWordAndWaitsThroughPauses()
    {
        var timeline = TestData.KaraokeTimeline() with
        {
            CaptionStyles = new Dictionary<string, TimelineCaptionStyle>
            {
                ["main"] = TestData.TimelineStyle() with { HighlightColor = "#FFD60A", Uppercase = true },
            },
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1"),
                TestData.TimelineScene("s2", 2000, 2000, "img_s2") with
                {
                    Captions =
                    [
                        new Caption
                        {
                            Text = "Hôm qua,\nchín {giờ}",
                            StartMs = 100,
                            EndMs = 1500,
                            StyleId = "main",
                            Words =
                            [
                                new CaptionWord { Text = "Hôm", StartMs = 113, EndMs = 313 },
                                new CaptionWord { Text = "qua,", StartMs = 313, EndMs = 688 },
                                new CaptionWord { Text = "chín", StartMs = 875, EndMs = 1125 },
                                new CaptionWord { Text = "{giờ}", StartMs = 1125, EndMs = 1400 },
                            ],
                        },
                    ],
                },
            ],
        };

        var ass = AssSubtitleWriter.Write(timeline);

        // Centiseconds from the event start (2.10 s): 1 + 20 + 38 + 19 + 25 + 27 = 130 = 3.40 s - 2.10 s.
        Assert.Contains(
            @"Dialogue: 0,0:00:02.10,0:00:03.50,main,,0,0,0,,{\1c&H0AD6FF&\2c&HFFFFFF&}{\k1}{\kf20}HÔM {\kf38}QUA,\N{\k19}{\kf25}CHÍN {\kf27}(GIỜ)" + "\n",
            ass);
    }

    [Fact]
    public void Write_WordsWithoutHighlightOrHighlightWithoutWords_StayPlain()
    {
        var karaoke = TestData.KaraokeTimeline();
        var noHighlight = karaoke with { CaptionStyles = TestData.Timeline().CaptionStyles };
        var noWords = TestData.Timeline() with { CaptionStyles = karaoke.CaptionStyles };

        Assert.EndsWith(",main,,0,0,0,,Xin chào\n", AssSubtitleWriter.Write(noHighlight));
        Assert.EndsWith(",main,,0,0,0,,Xin chào\n", AssSubtitleWriter.Write(noWords));
        Assert.Contains(@",main,,0,0,0,,{\1c&H0AD6FF&\2c&HFFFFFF&}{\k5}{\kf40}Xin {\k10}{\kf60}chào" + "\n", AssSubtitleWriter.Write(karaoke));
    }

    [Theory]
    [InlineData("Xin|chao")]
    [InlineData("Xin")]
    [InlineData("Xin|chào|bạn")]
    public void Karaoke_WordsNotSpellingTheText_FallsBackToPlain(string texts)
    {
        var words = texts.Split('|').Select((text, i) => new CaptionWord { Text = text, StartMs = i * 100, EndMs = i * 100 + 50 }).ToList();

        Assert.Null(AssSubtitleWriter.Karaoke("Xin chào", words, 0, 0, false, "#FFFFFF", "#FFD60A"));
    }

    [Fact]
    public void Karaoke_PunctuationOnlyTokenAndLeadingBreak_AreKept()
    {
        CaptionWord[] words =
        [
            new() { Text = "Ơ", StartMs = 0, EndMs = 200 },
            new() { Text = "–", StartMs = 200, EndMs = 200 },
            new() { Text = "kìa", StartMs = 300, EndMs = 600 },
        ];

        Assert.Equal(
            @"{\1c&H0AD6FF&\2c&HFFFFFF&}\N{\kf20}Ơ {\kf0}– {\k10}{\kf30}kìa",
            AssSubtitleWriter.Karaoke("\nƠ – kìa", words, 0, 0, false, "#FFFFFF", "#FFD60A"));
    }
}
