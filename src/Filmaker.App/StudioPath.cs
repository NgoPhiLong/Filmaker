using System.IO;

namespace Filmaker.App;

internal static class StudioPath
{
    public static bool IsStudio(string path) => File.Exists(Path.Combine(path, "brand", "brand.json"));

    public static string Resolve(string[] args)
    {
        string? explicitPath = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] != "--studio" || explicitPath is not null || index + 1 >= args.Length)
            {
                throw new ArgumentException("Cú pháp: Filmaker.App.exe [--studio <đường-dẫn>]");
            }

            explicitPath = args[++index];
        }

        if (explicitPath is not null)
        {
            var path = Path.GetFullPath(explicitPath);
            return IsStudio(path)
                ? path
                : throw new DirectoryNotFoundException($"Không tìm thấy brand\\brand.json trong studio: {path}");
        }

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            for (var directory = new DirectoryInfo(Path.GetFullPath(start)); directory is not null; directory = directory.Parent)
            {
                var studio = Path.Combine(directory.FullName, "studio");
                if (IsStudio(studio))
                {
                    return studio;
                }

                if (IsStudio(directory.FullName))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Không tìm thấy studio cạnh ứng dụng.");
    }
}
