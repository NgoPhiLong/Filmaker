using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Speech;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Speech;

public sealed class VoiceGeneratorTests
{
    private sealed class FakeSynthesizer : ISpeechSynthesizer
    {
        public List<SpeechRequest> Requests { get; } = [];

        public string? FailOnText { get; set; }

        public bool SupportsWordTimings { get; set; }

        public Task<SpeechResult> SynthesizeAsync(SpeechRequest request, string audioPath, string? subtitlePath, CancellationToken cancellationToken)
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

            var words = request.Text.Split(' ').Select((word, index) => new SpokenWord(word, 100 + index * 300, 350 + index * 300)).ToArray();
            return Task.FromResult(SupportsWordTimings ? new SpeechResult(words) : SpeechResult.WithoutWords);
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
    public async Task Generate_WithWordTimings_WritesWordsTiedToTheAudio()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer { SupportsWordTimings = true };

        await new VoiceGenerator(synthesizer).GenerateAsync(TwoLineStory("Hai ba"), temp.Root, false, null, CancellationToken.None);

        var audio = temp.Combine("assets/voice/s01-2.mp3");
        var timings = VoiceWords.ReadMatching(audio);
        Assert.NotNull(timings);
        Assert.Equal(temp.Combine("assets/voice/s01-2.words.json"), VoiceWords.WordsPathFor(audio));
        Assert.Equal(("vi-VN-HoaiMyNeural", "+50%"), (timings.Voice, timings.Rate));
        Assert.Equal([new SpokenWord("Hai", 100, 350), new SpokenWord("ba", 400, 650)], timings.Words);

        File.WriteAllText(audio, "re-recorded");
        Assert.Null(VoiceWords.ReadMatching(audio));
    }

    [Fact]
    public async Task Generate_RedoesUpToDateLinesThatLackWordTimingsOnce()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer();
        var generator = new VoiceGenerator(synthesizer);
        await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        synthesizer.Requests.Clear();

        var withoutSupport = await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        Assert.Empty(synthesizer.Requests);
        Assert.Equal(2, withoutSupport.Count(VoiceLineState.UpToDate));

        synthesizer.SupportsWordTimings = true;
        var upgraded = await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        Assert.Equal(2, synthesizer.Requests.Count);
        Assert.Equal(2, upgraded.Count(VoiceLineState.Generated));
        Assert.True(File.Exists(temp.Combine("assets/voice/s01-1.words.json")));

        synthesizer.Requests.Clear();
        var again = await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        Assert.Empty(synthesizer.Requests);
        Assert.Equal(2, again.Count(VoiceLineState.UpToDate));
    }

    [Fact]
    public async Task Generate_KeepsLineUpToDateWhenFetchingMissingWordTimingsFails()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer();
        var generator = new VoiceGenerator(synthesizer);
        await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);

        synthesizer.SupportsWordTimings = true;
        synthesizer.FailOnText = "Một";
        var result = await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);

        Assert.False(result.HasFailures);
        Assert.Equal(VoiceLineState.UpToDate, result.Lines[0].State);
        Assert.Contains("không có mạng", result.Lines[0].Message);
        Assert.Equal("mp3:Một", File.ReadAllText(temp.Combine("assets/voice/s01-1.mp3")));
        Assert.Equal(VoiceLineState.Generated, result.Lines[1].State);
    }

    [Fact]
    public async Task Generate_WithoutWordTimings_RemovesOutdatedWordsFile()
    {
        using var temp = new TempDirectory("voice");
        var synthesizer = new FakeSynthesizer { SupportsWordTimings = true };
        var generator = new VoiceGenerator(synthesizer);
        await generator.GenerateAsync(TwoLineStory(), temp.Root, false, null, CancellationToken.None);
        Assert.True(File.Exists(temp.Combine("assets/voice/s01-2.words.json")));

        synthesizer.SupportsWordTimings = false;
        await generator.GenerateAsync(TwoLineStory("Hai mới"), temp.Root, false, null, CancellationToken.None);

        Assert.False(File.Exists(temp.Combine("assets/voice/s01-2.words.json")));
        Assert.True(File.Exists(temp.Combine("assets/voice/s01-1.words.json")));
    }

    [Fact]
    public void ParseWords_ConvertsServiceTicksToSortedMilliseconds()
    {
        const string json = """
            {"words": [
              {"text": "đâu", "offset": 5500000, "duration": 2375000},
              {"text": "Lương", "offset": 1250000, "duration": 2374999},
              {"text": " ", "offset": 3000000, "duration": 10},
              {"text": "đi", "offset": 3625000, "duration": 1875000}
            ]}
            """;

        var words = EdgeTtsClient.ParseWords(json);

        Assert.Equal([new SpokenWord("Lương", 125, 362), new SpokenWord("đi", 363, 550), new SpokenWord("đâu", 550, 788)], words);
        Assert.Empty(EdgeTtsClient.ParseWords("""{"words": []}"""));
        Assert.Throws<EdgeTtsException>(() => EdgeTtsClient.ParseWords("""{"word": []}"""));
    }

    [Fact]
    public void WordsScript_IsEmbedded()
    {
        using var script = typeof(EdgeTtsClient).Assembly.GetManifestResourceStream(EdgeTtsClient.WordsScriptResource);
        Assert.NotNull(script);
        Assert.Contains("WordBoundary", new StreamReader(script).ReadToEnd());
    }

    [Fact]
    public void InterpreterCandidates_PreferThePythonThatOwnsEdgeTts()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = new[] { @"C:\Tools", @"C:\Users\me\AppData\Local\Microsoft\WindowsApps" };
        var module = new EdgeTtsCommand(@"C:\Py\python.exe", ["-m", "edge_tts"]);
        Assert.Equal(
            [@"C:\Py\python.exe", @"C:\Users\me\pipx\venvs\edge-tts\Scripts\python.exe", @"C:\Users\me\.local\pipx\venvs\edge-tts\Scripts\python.exe",
             @"C:\Users\me\.local\share\pipx\venvs\edge-tts\Scripts\python.exe", @"C:\Tools\python.exe"],
            EdgeTtsCommand.InterpreterCandidates(module, path, @"C:\Users\me", @"C:\Users\me\AppData\Local"));

        var userInstall = new EdgeTtsCommand(@"C:\Users\me\AppData\Roaming\Python\Python312\Scripts\edge-tts.exe", []);
        Assert.Equal(
            [@"C:\Users\me\AppData\Roaming\Python\Python312\Scripts\python.exe", @"C:\Users\me\AppData\Roaming\Python\Python312\python.exe",
             @"C:\Users\me\AppData\Local\Programs\Python\Python312\python.exe", @"C:\Tools\python.exe"],
            EdgeTtsCommand.InterpreterCandidates(userInstall, path, null, @"C:\Users\me\AppData\Local"));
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
