using LongAnimation.Tests.TestSupport;
using LongAnimation.Core.Studio;

namespace LongAnimation.Tests.Web;

public sealed class StudioCatalogTests
{
    [Fact]
    public void List_FindsStoriesAndSkipsGeneratedFolders_WithoutHidingInvalidJson()
    {
        using var temp = new TempDirectory("catalog");
        temp.WriteText("studio/brand/brand.json", "{}");
        temp.WriteText("studio/examples/a/story.json", """{"title":"Xin chào"}""");
        temp.WriteText("studio/examples/b/story.json", "{ broken");
        temp.WriteText("studio/examples/a/assets/story.json", """{"title":"Ignored"}""");
        temp.WriteText("studio/examples/a/output/story.json", """{"title":"Ignored"}""");
        temp.WriteText("studio/.hidden/story.json", """{"title":"Ignored"}""");
        var catalog = new StudioCatalog(temp.Combine("studio"));

        var stories = catalog.List();

        Assert.Equal(2, stories.Count);
        Assert.Equal("Xin chào", stories[0].Title);
        Assert.Equal("(Story JSON không hợp lệ)", stories[1].Title);
        Assert.Equal(temp.Combine("studio/examples/a/story.json"), catalog.ResolveStory(stories[0].Path));
        Assert.Throws<ArgumentException>(() => catalog.ResolveStory(Path.Combine("..", "story.json")));
        Assert.Equal(temp.Combine("studio"), StudioCatalog.FindDefaultRoot(temp.Combine("studio/examples/a")));
        Assert.Equal(temp.Combine("studio"), StudioCatalog.FindDefaultRoot(temp.Root));
    }

    [Fact]
    public void FindDefaultRoot_MissingStudio_ReportsError()
    {
        using var temp = new TempDirectory("no-studio");
        var ex = Assert.Throws<InvalidOperationException>(() => StudioCatalog.FindDefaultRoot(temp.Root));
        Assert.Contains("--studio", ex.Message);
    }
}
