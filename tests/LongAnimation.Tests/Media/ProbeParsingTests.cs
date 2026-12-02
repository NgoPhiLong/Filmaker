using System.Text.Json;
using LongAnimation.Core.Timelines;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Media;

public sealed class FfprobeParseTests
{
    [Fact]
    public void Parse_PngImage_HasSizeButNoDuration()
    {
        var info = FfprobeMediaProbe.Parse("""
            {
              "streams": [{ "index": 0, "codec_name": "png", "codec_type": "video", "width": 1080, "height": 1920 }],
              "format": { "format_name": "png_pipe", "duration": "N/A" }
            }
            """);

        Assert.Equal(new MediaInfo(null, 1080, 1920, HasVideo: true, HasAudio: false), info);
    }

    [Fact]
    public void Parse_WavVoice_ReadsFormatDuration()
    {
        var info = FfprobeMediaProbe.Parse("""
            {
              "streams": [{ "codec_type": "audio", "sample_rate": "48000", "duration": "1.520000" }],
              "format": { "duration": "1.523000" }
            }
            """);

        Assert.Equal(new MediaInfo(1523, null, null, HasVideo: false, HasAudio: true), info);
    }

    [Fact]
    public void Parse_Mp3WithCoverArt_IgnoresAttachedPicture()
    {
        var info = FfprobeMediaProbe.Parse("""
            {
              "streams": [
                { "codec_type": "audio", "duration": "12.500000" },
                { "codec_type": "video", "width": 600, "height": 600, "disposition": { "default": 0, "attached_pic": 1 } }
              ],
              "format": { "duration": "12.500000" }
            }
            """);

        Assert.Equal(new MediaInfo(12500, null, null, HasVideo: false, HasAudio: true), info);
    }

    [Fact]
    public void Parse_NoFormatDuration_UsesLongestStream()
    {
        var info = FfprobeMediaProbe.Parse("""
            {
              "streams": [
                { "codec_type": "video", "width": 1920, "height": 1080, "duration": "2.000000", "disposition": { "attached_pic": 0 } },
                { "codec_type": "audio", "duration": "2.041" },
                { "codec_type": "data", "duration": "99.0" }
              ],
              "format": {}
            }
            """);

        Assert.Equal(new MediaInfo(2041, 1920, 1080, HasVideo: true, HasAudio: true), info);
    }

    [Fact]
    public void Parse_ZeroSizeAndDuration_AreTreatedAsUnknown()
    {
        var info = FfprobeMediaProbe.Parse("""
            { "streams": [{ "codec_type": "video", "width": 0, "height": 0 }], "format": { "duration": "0.000000" } }
            """);

        Assert.Equal(new MediaInfo(null, null, null, HasVideo: true, HasAudio: false), info);
    }

    [Fact]
    public void Parse_NotJson_Throws()
    {
        Assert.ThrowsAny<JsonException>(() => FfprobeMediaProbe.Parse("Invalid data found when processing input"));
    }
}

public sealed class RenderVerificationTests
{
    [Fact]
    public void ParseVerification_EncodedVideo_ReadsFirstVideoStreamAndAudioPresence()
    {
        var info = VideoRenderer.ParseVerification("""
            {
              "streams": [
                { "index": 0, "codec_type": "video", "width": 1080, "height": 1920, "nb_read_packets": "1141" },
                { "index": 1, "codec_type": "audio", "nb_read_packets": "1784" },
                { "index": 2, "codec_type": "video", "width": 320, "height": 240, "nb_read_packets": "3" }
              ]
            }
            """);

        Assert.Equal(new VideoRenderer.VerificationInfo(1141, 1080, 1920, HasAudio: true), info);
    }

    [Fact]
    public void ParseVerification_NumericValuesWithoutAudio_AreRead()
    {
        var info = VideoRenderer.ParseVerification("""
            { "streams": [{ "codec_type": "video", "width": 1080, "height": 1920, "nb_read_packets": 120 }] }
            """);

        Assert.Equal(new VideoRenderer.VerificationInfo(120, 1080, 1920, HasAudio: false), info);
    }

    [Fact]
    public void ParseVerification_NoStreams_ReturnsUnknowns()
    {
        Assert.Equal(new VideoRenderer.VerificationInfo(null, null, null, HasAudio: false), VideoRenderer.ParseVerification("{}"));
    }

    [Fact]
    public void DefaultOutputPath_IsOutputFolderNextToTimeline()
    {
        using var temp = new TempDirectory("output-path");
        var timelinePath = Path.Combine(temp.Root, "story", "timeline.json");

        var output = VideoRenderer.DefaultOutputPath(TestData.Timeline(), timelinePath);

        Assert.Equal(Path.Combine(temp.Root, "story", "output", "test-timeline.mp4"), output);
    }
}
