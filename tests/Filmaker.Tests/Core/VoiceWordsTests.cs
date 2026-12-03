using Filmaker.Core.Scripts;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

public sealed class VoiceWordsTests
{
    private static string WordsJson(string hash, string words = """[{ "text": "Xin", "startMs": 120, "endMs": 300 }, { "text": "chào", "startMs": 300, "endMs": 640 }]""") => $$"""
        { "version": 1, "voice": "vi-VN-HoaiMyNeural", "rate": "+0%", "audioSha256": "{{hash}}", "words": {{words}} }
        """;

    [Fact]
    public void ReadMatching_ReturnsWordsOnlyForTheAudioTheyWereMadeFrom()
    {
        using var temp = new TempDirectory("words");
        temp.WriteText("assets/voice/s01-1.mp3", "audio");
        var hash = VoiceWords.HashFile(temp.Combine("assets/voice/s01-1.mp3"));
        temp.WriteText("assets/voice/s01-1.words.json", WordsJson(hash.ToLowerInvariant()));

        var timings = VoiceWords.ReadMatching(temp.Root, "assets/voice/s01-1.mp3");

        Assert.NotNull(timings);
        Assert.Equal([new SpokenWord("Xin", 120, 300), new SpokenWord("chào", 300, 640)], timings.Words);
        Assert.Null(VoiceWords.ReadMatching(temp.Root, "assets/voice/s01-2.mp3"));

        temp.WriteText("assets/voice/s01-1.mp3", "new recording");
        Assert.Null(VoiceWords.ReadMatching(temp.Root, "assets/voice/s01-1.mp3"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "version": 2, "voice": "v", "rate": "+0%", "audioSha256": "AB", "words": [] }""")]
    [InlineData("""{ "version": 1, "voice": "v", "rate": "+0%", "audioSha256": "AB", "words": [], "extra": 1 }""")]
    [InlineData("""{ "version": 1, "voice": "v", "rate": "+0%", "audioSha256": "AB", "words": [{ "text": "b", "startMs": 500, "endMs": 600 }, { "text": "a", "startMs": 100, "endMs": 200 }] }""")]
    [InlineData("""{ "version": 1, "voice": "v", "rate": "+0%", "audioSha256": "AB", "words": [{ "text": "a", "startMs": 500, "endMs": 400 }] }""")]
    [InlineData("""{ "version": 1, "voice": "v", "rate": "+0%", "audioSha256": "AB", "words": [{ "text": " ", "startMs": 0, "endMs": 10 }] }""")]
    public void Read_RejectsMalformedFiles(string json)
    {
        using var temp = new TempDirectory("words");
        temp.WriteText("x.words.json", json);

        Assert.Null(VoiceWords.Read(temp.Combine("x.words.json")));
    }

    [Fact]
    public void Serialize_RoundTrips()
    {
        using var temp = new TempDirectory("words");
        var timings = new VoiceWordTimings
        {
            Version = 1, Voice = "vi-VN-NamMinhNeural", Rate = "-5%", AudioSha256 = "ABC",
            Words = [new SpokenWord("Lương", 125, 362)],
        };
        temp.WriteText("a.words.json", VoiceWords.Serialize(timings));

        var read = VoiceWords.Read(temp.Combine("a.words.json"));

        Assert.NotNull(read);
        Assert.Equal(timings.Words, read.Words);
        Assert.Equal(VoiceWords.Serialize(timings), VoiceWords.Serialize(read));
    }

    [Theory]
    [InlineData("assets/voice/s01-2.mp3", "assets/voice/s01-2.words.json")]
    [InlineData(@"C:\a.b\voice", @"C:\a.b\voice.words.json")]
    public void WordsPathFor_ReplacesTheExtension(string audio, string expected) =>
        Assert.Equal(expected, VoiceWords.WordsPathFor(audio));
}
