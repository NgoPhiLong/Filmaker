using Filmaker.Core.Models;
using Filmaker.Speech;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Speech;

public sealed class VoiceGeneratorTests
{
    private sealed class FakeSynthesizer : ISpeechSynthesizer
    {
        public List<SpeechRequest> Requests { get; } = [];

        public string? FailOnText { get; set; }

        public Task SynthesizeAsync(SpeechRequest request, string audioPath, string? subtitlePath, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (request.Text == FailOnText)
            {
                throw new EdgeTtsException("không có mạng");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            File.WriteAllText(audioPath, "mp3:" + request.Text);
            if (subtitlePath is not null)
            {
                File.WriteAllText(subtitlePath, "1\r\n00:00:00,000 --> 00:00:01,000\r\n" + request.Text + "\r\n");
            }

            return Task.CompletedTask;
        }
    }

    private static Story TwoLineStory(string second = "Hai") => TestData.Story(
        TestData.Scene("s01", Beat.Hook, 3, TestData.Line("Một"), TestData.Line(second, Story.Narrator) with { Speed = 1.5 }));

    [Fact]
    public async Task Generate_WritesAudioSubtitlesAndManifest()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer();
        var progress = new List<VoiceProgress>();

        var result = await new VoiceGenerator(synthesizer).GenerateAsync(TwoLineStory(), temp.Root, overwrite: false,
            new InlineProgress(progress.Add), CancellationToken.None);

        Assert.Equal(2, result.Count(VoiceLineState.Generated));
        Assert.False(result.HasFailures);
        Assert.Equal("mp3:Một", File.ReadAllText(temp.Combine("assets/voice/s01-1.mp3")));
        Assert.True(File.Exists(temp.Combine("assets/voice/s01-2.srt")));
        Assert.True(File.Exists(temp.Combine(VoiceGenerator.ManifestFile)));
        Assert.Equal(new SpeechRequest("Hai", "vi-VN-HoaiMyNeural", "+50%"), synthesizer.Requests[1]);
        Assert.Equal([1, 2], progress.Select(item => item.Index));
    }

    [Fact]
    public async Task Generate_SkipsUpToDateLinesAndRedoesEditedOnes()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer();
        var generator = new VoiceGenerator(synthesizer);
        await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        synthesizer.Requests.Clear();

        var unchanged = await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        Assert.Empty(synthesizer.Requests);
        Assert.Equal(2, unchanged.Count(VoiceLineState.UpToDate));

        Assert.Equal(VoiceLineState.Stale, VoiceGenerator.Inspect(TwoLineStory("Hai mới"), temp.Root)[1].State);
        var edited = await generator.GenerateAsync(TwoLineStory("Hai mới"), temp.Root, false, null, CancellationToken.None);
        Assert.Equal("Hai mới", Assert.Single(synthesizer.Requests).Text);
        Assert.Equal(VoiceLineState.Generated, edited.Lines[1].State);

        synthesizer.Requests.Clear();
        await generator.GenerateAsync(TwoLineStory("Hai mới"), temp.Root, overwrite: true, null, CancellationToken.None);
        Assert.Equal(2, synthesizer.Requests.Count);
    }

    [Fact]
    public async Task Generate_NeverReplacesRecordedFiles()
    {
        using var temp = new TempDirectory("voice");
        temp.WriteText("assets/voice/s01-1.wav", "recorded wav");
        temp.WriteText("assets/voice/s01-2.mp3", "my own mp3");
        var synthesizer = new FakeSynthesizer();

        var result = await new VoiceGenerator(synthesizer).GenerateAsync(TwoLineStory(), temp.Root, overwrite: true, null, CancellationToken.None);

        Assert.Empty(synthesizer.Requests);
        Assert.Equal(2, result.Count(VoiceLineState.Recorded));
        Assert.Equal("my own mp3", File.ReadAllText(temp.Combine("assets/voice/s01-2.mp3")));
        Assert.False(File.Exists(temp.Combine("assets/voice/s01-1.mp3")));
    }

    [Fact]
    public async Task Generate_KeepsSceneLevelRecordingOfSingleLineScene()
    {
        using var temp = new TempDirectory("voice");
        temp.WriteText("assets/voice/s01.wav", "recorded");
        var synthesizer = new FakeSynthesizer();
        var story = TestData.Story(TestData.Scene("s01", Beat.Hook, 3, TestData.Line("Một")));

        var result = await new VoiceGenerator(synthesizer).GenerateAsync(story, temp.Root, false, null, CancellationToken.None);

        Assert.Empty(synthesizer.Requests);
        Assert.Equal(VoiceLineState.Recorded, Assert.Single(result.Lines).State);
    }

    [Fact]
    public async Task Generate_ReportsFailuresAndContinues()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer { FailOnText = "Một" };
        var story = TwoLineStory() with { Language = "ja-JP" };

        var noVoice = await new VoiceGenerator(synthesizer).GenerateAsync(story, temp.Root, false, null, CancellationToken.None);
        Assert.Equal(2, noVoice.Count(VoiceLineState.Failed));
        Assert.Empty(synthesizer.Requests);

        var result = await new VoiceGenerator(synthesizer).GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        Assert.True(result.HasFailures);
        Assert.Equal("không có mạng", result.Lines[0].Message);
        Assert.Equal(VoiceLineState.Generated, result.Lines[1].State);
        Assert.Equal(VoiceLineState.Missing, VoiceGenerator.Inspect(TwoLineStory(), temp.Root)[0].State);
    }

    [Fact]
    public async Task Generate_StopsWhenCancelled()
    {
        using var temp = new TempDirectory("voice");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new VoiceGenerator(new FakeSynthesizer()).GenerateAsync(TwoLineStory(), temp.Root, false, null, cancellation.Token));
    }

    [Fact]
    public void ParseVoices_ReadsTheVoiceTable()
    {
        const string output = """
            Name                              Gender    ContentCategories      VoicePersonalities
            --------------------------------  --------  ---------------------  --------------------------------------
            af-ZA-AdriNeural                  Female    General                Friendly, Positive
            vi-VN-NamMinhNeural               Male      General                Friendly, Positive
            en-US-AvaMultilingualNeural       Female    Conversation, Copilot  Expressive, Caring
            """;

        var voices = EdgeTtsClient.ParseVoices(output);

        Assert.Equal(["af-ZA-AdriNeural", "vi-VN-NamMinhNeural", "en-US-AvaMultilingualNeural"], voices.Select(voice => voice.Name));
        Assert.Equal("Male", voices[1].Gender);
        Assert.Equal("vi-VN", voices[1].Locale);
    }

    [Theory]
    [InlineData("", "vi-VN-HoaiMyNeural", "+0%", null)]
    [InlineData("Xin chào", "--list-voices", "+0%", null)]
    [InlineData("Xin chào", "vi-VN-HoaiMyNeural", "10%", null)]
    [InlineData("Xin chào", "vi-VN-HoaiMyNeural", "+0%", "high")]
    public void Validate_RejectsUnsafeRequests(string text, string voice, string rate, string? pitch)
    {
        Assert.Throws<EdgeTtsException>(() => EdgeTtsClient.Validate(new SpeechRequest(text, voice, rate, pitch)));
    }

    [Fact]
    public void Validate_AcceptsTypicalRequest()
    {
        EdgeTtsClient.Validate(new SpeechRequest("Xin chào", "vi-VN-HoaiMyNeural", "-10%", "+5Hz", "+0%"));
    }

    private sealed class InlineProgress(Action<VoiceProgress> report) : IProgress<VoiceProgress>
    {
        public void Report(VoiceProgress value) => report(value);
    }
}
