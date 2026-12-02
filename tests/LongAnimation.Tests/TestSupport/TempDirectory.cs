using System.Text;

namespace LongAnimation.Tests.TestSupport;

/// <summary>
/// Unique scratch folder under <c>%TEMP%\longanim-tests</c> (never inside the OneDrive-synced repository).
/// Dispose clears read-only attributes first, then deletes the tree.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public TempDirectory(string? prefix = null)
    {
        var name = (string.IsNullOrEmpty(prefix) ? "" : prefix + "-") + Guid.NewGuid().ToString("N")[..12];
        Root = Directory.CreateDirectory(System.IO.Path.Combine(BaseRoot, name)).FullName;
    }

    public static string BaseRoot => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "longanim-tests");

    public string Root { get; }

    /// <summary>Full path of a file/folder inside the temp folder; '/' separators are accepted.</summary>
    public string Combine(string relativePath) =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(Root, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar)));

    public string CreateDirectory(string relativePath) => Directory.CreateDirectory(Combine(relativePath)).FullName;

    public string WriteText(string relativePath, string content)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Utf8NoBom);
        return path;
    }

    public string WriteBytes(string relativePath, byte[] content)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose() => DeleteTree(Root);

    /// <summary>Best-effort recursive delete that also handles read-only files and folders.</summary>
    public static void DeleteTree(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!Directory.Exists(path))
                {
                    return;
                }

                ClearReadOnly(new DirectoryInfo(path));
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    private static void ClearReadOnly(DirectoryInfo directory)
    {
        directory.Attributes &= ~FileAttributes.ReadOnly;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true };
        foreach (var entry in directory.EnumerateFileSystemInfos("*", options))
        {
            if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }
        }
    }
}
