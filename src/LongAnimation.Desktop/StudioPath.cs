namespace LongAnimation.Desktop;

internal static class StudioPath
{
    public static string Resolve(string[] args)
    {
        string? explicitPath = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] != "--studio" || explicitPath is not null || index + 1 >= args.Length)
            {
                throw new ArgumentException("Cú pháp: LongAnimation.Desktop.exe [--studio <đường-dẫn>]");
            }

            explicitPath = args[++index];
        }

        if (explicitPath is not null)
        {
            var path = Path.GetFullPath(explicitPath);
            return File.Exists(Path.Combine(path, "brand", "brand.json"))
                ? path
                : throw new DirectoryNotFoundException($"Không tìm thấy brand\\brand.json trong studio: {path}");
        }

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            for (var directory = new DirectoryInfo(Path.GetFullPath(start)); directory is not null; directory = directory.Parent)
            {
                var studio = Path.Combine(directory.FullName, "studio");
                if (File.Exists(Path.Combine(studio, "brand", "brand.json")))
                {
                    return studio;
                }

                if (File.Exists(Path.Combine(directory.FullName, "brand", "brand.json")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Không tìm thấy studio. Hãy truyền đường dẫn bằng --studio.");
    }
}
