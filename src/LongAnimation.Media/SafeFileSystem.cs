namespace LongAnimation.Media;

/// <summary>
/// File-system operations that survive sync clients: OneDrive marks every synced folder read-only (which makes
/// RemoveDirectory fail) and, like antivirus, may briefly hold handles on freshly written files.
/// </summary>
internal static class SafeFileSystem
{
    private const int Attempts = 5;

    public static void DeleteDirectory(string path) => Retry(() => DeleteTree(new DirectoryInfo(path)));

    public static void MoveFile(string source, string destination) => Retry(() => File.Move(source, destination, overwrite: true));

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            DeleteDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    private static void DeleteTree(DirectoryInfo directory)
    {
        if (!directory.Exists)
        {
            return;
        }

        foreach (var entry in directory.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
        {
            if (entry is DirectoryInfo child && child.LinkTarget is null)
            {
                DeleteTree(child);
                continue;
            }

            ClearReadOnly(entry);
            entry.Delete();
        }

        ClearReadOnly(directory);
        directory.Delete();
    }

    private static void ClearReadOnly(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < Attempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }
}
