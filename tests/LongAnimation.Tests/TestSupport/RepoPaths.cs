namespace LongAnimation.Tests.TestSupport;

/// <summary>Read-only fixture files of the repository (never write here).</summary>
public static class RepoPaths
{
    private static readonly Lazy<string> RootPath = new(FindRoot);

    public static string Root => RootPath.Value;

    public static string Studio => Path.Combine(Root, "studio");

    public static string BrandJson => Path.Combine(Studio, "brand", "brand.json");

    public static string CharacterJson => Path.Combine(Studio, "characters", "long", "character.json");

    public static string ExampleDirectory => Path.Combine(Studio, "examples", "luong-di-dau-mat-roi");

    public static string ExampleStory => Path.Combine(ExampleDirectory, "story.json");

    public static string ExampleTimeline => Path.Combine(ExampleDirectory, "timeline.json");

    public static string CaptionFont => Path.Combine(Studio, "brand", "fonts", "BeVietnamPro-ExtraBold.ttf");

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "studio", "brand", "brand.json")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root (folder containing studio/brand/brand.json) not found above " + AppContext.BaseDirectory);
    }
}
