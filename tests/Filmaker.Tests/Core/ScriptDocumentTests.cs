using Filmaker.Core.Json;
using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Core.Validation;
using Filmaker.Tests.TestSupport;

namespace Filmaker.Tests.Core;

public sealed class ScriptDocumentTests
{
    private static string WriteStory(StudioFixture studio, Story? story = null)
    {
        var path = studio.Temp.Combine("stories/demo/story.json");
        StudioJson.WriteFile(path, story ?? TestData.CleanStory());
        return path;
    }

    [Fact]
    public void Load_ReadsStoryAndLibrary()
    {
        using var studio = new StudioFixture();
        var document = ScriptDocument.Load(WriteStory(studio));

        Assert.Equal("test-story", document.Story.Id);
        Assert.NotNull(document.Library.FindCharacter(TestData.CharacterId));
        Assert.False(document.IsDirty);
        Assert.False(document.Validate().HasErrors);
    }

    [Fact]
    public void Load_RejectsDocumentThatBreaksTheSchema()
    {
        using var studio = new StudioFixture();
        var path = studio.Temp.WriteText("stories/demo/story.json", "{ \"schemaVersion\": 1 }");

        var error = Assert.Throws<ScriptException>(() => ScriptDocument.Load(path));
        Assert.True(error.Report!.HasErrors);
    }

    [Fact]
    public void Save_WritesEditedDialogueAndClearsDirtyFlag()
    {
        using var studio = new StudioFixture();
        var path = WriteStory(studio);
        var document = ScriptDocument.Load(path);
        var scene = document.Story.Scenes[0];

        document.ReplaceScene(0, scene with { Dialogue = [TestData.Line("Lương về rồi!"), TestData.Line("Hay quá!")] });
        Assert.True(document.IsDirty);
        document.Save();

        Assert.False(document.IsDirty);
        var reloaded = ScriptDocument.Load(path);
        Assert.Equal(["Lương về rồi!", "Hay quá!"], reloaded.Story.Scenes[0].Dialogue.Select(line => line.Text));
    }

    [Fact]
    public void Save_RefusesRuleErrorsAndLeavesFileUntouched()
    {
        using var studio = new StudioFixture();
        var path = WriteStory(studio);
        var before = File.ReadAllText(path);
        var document = ScriptDocument.Load(path);

        document.ReplaceScene(0, document.Story.Scenes[0] with { Dialogue = [TestData.Line("Xin chào", speaker: "stranger")] });
        var error = Assert.Throws<ScriptException>(() => document.Save());

        Assert.Contains(error.Report!.Issues, issue => issue.Code == "STORY_UNKNOWN_SPEAKER");
        Assert.Equal(before, File.ReadAllText(path));
        Assert.True(document.IsDirty);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public void Save_RefusesToOverwriteExternalChanges()
    {
        using var studio = new StudioFixture();
        var path = WriteStory(studio);
        var document = ScriptDocument.Load(path);
        document.Replace(document.Story with { Title = "Tiêu đề mới" });
        File.AppendAllText(path, "\n");

        var error = Assert.Throws<ScriptException>(() => document.Save());

        Assert.Contains("thay đổi bên ngoài", error.Message);
        Assert.DoesNotContain("Tiêu đề mới", File.ReadAllText(path));
    }

    [Fact]
    public void Scenes_CanBeAddedMovedAndRemoved()
    {
        using var studio = new StudioFixture();
        var document = ScriptDocument.Load(WriteStory(studio));
        var count = document.Story.Scenes.Count;
        var created = document.CreateScene();

        Assert.DoesNotContain(created.Id, document.Story.Scenes.Select(scene => scene.Id));
        document.InsertScene(1, created);
        Assert.Equal(created.Id, document.Story.Scenes[1].Id);
        document.MoveScene(1, 2);
        Assert.Equal(created.Id, document.Story.Scenes[2].Id);
        Assert.False(document.Validate().HasErrors);
        document.RemoveScene(2);
        Assert.Equal(count, document.Story.Scenes.Count);
    }

    [Fact]
    public void RemoveScene_KeepsAtLeastOneScene()
    {
        using var studio = new StudioFixture();
        var document = ScriptDocument.Load(WriteStory(studio, TestData.Story(TestData.Scene("s01", Beat.Hook, 3))));

        Assert.Throws<ScriptException>(() => document.RemoveScene(0));
    }

    [Fact]
    public void SetVoices_RoundTripsThroughSchema()
    {
        using var studio = new StudioFixture();
        var path = WriteStory(studio);
        var document = ScriptDocument.Load(path);

        document.SetVoices("vi-VN-HoaiMyNeural", new Dictionary<string, string> { ["long"] = "vi-VN-NamMinhNeural", ["narrator"] = " " });
        document.Save();

        var story = ScriptDocument.Load(path).Story;
        Assert.Equal("vi-VN-HoaiMyNeural", story.Voice!.Default);
        Assert.Equal("vi-VN-NamMinhNeural", Assert.Single(story.Voice.Speakers!).Value);

        document.SetVoices(null, new Dictionary<string, string>());
        Assert.Null(document.Story.Voice);
    }

    [Fact]
    public void Schema_RejectsMalformedVoiceName()
    {
        var story = TestData.CleanStory() with { Voice = new StoryVoice { Default = "HoaiMy" } };
        var report = new ValidationReport();

        Assert.Null(DocumentLoader.Parse<Story>(StudioJson.Serialize(story), DocumentKind.Story, report.For("story.json")));
        Assert.True(report.HasErrors);
    }

    [Fact]
    public void VoiceLines_ResolveSpeakerDefaultAndLanguageVoices()
    {
        var story = TestData.Story(
            TestData.Scene("s01", Beat.Hook, 3, TestData.Line("Một"), TestData.Line("Hai", Story.Narrator) with { Speed = 1.2 }),
            TestData.Scene("s02", Beat.Cta, 3, TestData.Line("  Ba  ") with { Speed = 0.8 }));

        var lines = VoiceScript.Lines(story);
        Assert.Equal(["s01-1", "s01-2", "s02-1"], lines.Select(line => line.Key));
        Assert.Equal(["vi-VN-NamMinhNeural", "vi-VN-HoaiMyNeural", "vi-VN-NamMinhNeural"], lines.Select(line => line.Voice));
        Assert.Equal(["+0%", "+20%", "-20%"], lines.Select(line => line.Rate));
        Assert.Equal("Ba", lines[2].Text);
        Assert.Equal("assets/voice/s02-1.mp3", lines[2].AudioFile);
        Assert.Equal("assets/voice/s02-1.srt", lines[2].SubtitleFile);

        var custom = story with
        {
            Voice = new StoryVoice
            {
                Default = "vi-VN-HoaiMyNeural",
                Speakers = new Dictionary<string, string> { [Story.Narrator] = "en-US-GuyNeural" },
            },
        };
        Assert.Equal(["vi-VN-HoaiMyNeural", "en-US-GuyNeural", "vi-VN-HoaiMyNeural"], VoiceScript.Lines(custom).Select(line => line.Voice));
        Assert.Null(VoiceScript.DefaultVoice("ja-JP", narrator: false));
    }

    [Fact]
    public void Srt_UsesAbsoluteTimelineClock()
    {
        var timeline = TestData.Timeline() with
        {
            Scenes =
            [
                TestData.TimelineScene("s1", 0, 2000, "img_s1") with
                {
                    Captions = [new Caption { Text = "Xin chào", StartMs = 100, EndMs = 1200, StyleId = "main" }],
                },
                TestData.TimelineScene("s2", 3_723_004, 2000, "img_s2") with
                {
                    Captions = [new Caption { Text = "Dòng một\nDòng hai", StartMs = 0, EndMs = 500, StyleId = "main" }],
                },
            ],
        };

        var srt = SrtWriter.Write(SrtWriter.FromTimeline(timeline));

        Assert.Equal(
            "1\r\n00:00:00,100 --> 00:00:01,200\r\nXin chào\r\n\r\n2\r\n01:02:03,004 --> 01:02:03,504\r\nDòng một\r\nDòng hai\r\n\r\n",
            srt);
    }

    [Fact]
    public void Srt_SkipsEmptyAndInvertedCues()
    {
        var srt = SrtWriter.Write([new SrtCue(0, 0, "a"), new SrtCue(10, 20, "  "), new SrtCue(1000, 2500, "ok")]);

        Assert.Equal("1\r\n00:00:01,000 --> 00:00:02,500\r\nok\r\n\r\n", srt);
    }
}
