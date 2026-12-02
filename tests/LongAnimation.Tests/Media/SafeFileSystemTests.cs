using System.Diagnostics;
using LongAnimation.Media;
using LongAnimation.Tests.TestSupport;

namespace LongAnimation.Tests.Media;

public sealed class SafeFileSystemTests
{
    [Fact]
    public void DeleteDirectory_ReadOnlyFoldersAndFiles_DeletesTree()
    {
        using var temp = new TempDirectory("safe-fs");
        var work = temp.CreateDirectory("work");
        var nested = temp.CreateDirectory("work/fonts");
        var file = temp.WriteText("work/fonts/caption.ttf", "font");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        new DirectoryInfo(nested).Attributes |= FileAttributes.ReadOnly;
        new DirectoryInfo(work).Attributes |= FileAttributes.ReadOnly;

        SafeFileSystem.DeleteDirectory(work);

        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public void DeleteDirectory_MissingFolder_DoesNothing()
    {
        using var temp = new TempDirectory("safe-fs");

        SafeFileSystem.DeleteDirectory(temp.Combine("does-not-exist"));

        Assert.True(Directory.Exists(temp.Root));
    }

    [Fact]
    public void DeleteDirectory_JunctionInside_RemovesLinkButKeepsTarget()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory("safe-fs");
        var target = temp.CreateDirectory("shared-assets");
        var kept = temp.WriteText("shared-assets/keep.txt", "giữ lại");
        var work = temp.CreateDirectory("work");
        var link = Path.Combine(work, "assets");
        CreateJunction(link, target);
        Assert.True(File.Exists(Path.Combine(link, "keep.txt")));

        SafeFileSystem.DeleteDirectory(work);

        Assert.False(Directory.Exists(work));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void MoveFile_ExistingDestination_IsOverwritten()
    {
        using var temp = new TempDirectory("safe-fs");
        var source = temp.WriteText("video.partial.mp4", "mới");
        var destination = temp.WriteText("video.mp4", "cũ");

        SafeFileSystem.MoveFile(source, destination);

        Assert.False(File.Exists(source));
        Assert.Equal("mới", File.ReadAllText(destination));
    }

    [Fact]
    public void TryDeleteFile_LockedFile_DoesNotThrow()
    {
        using var temp = new TempDirectory("safe-fs");
        var file = temp.WriteText("locked.mp4", "x");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SafeFileSystem.TryDeleteFile(file);
            Assert.True(File.Exists(file));
        }

        SafeFileSystem.TryDeleteFile(file);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void TryDeleteDirectory_LockedFileInside_DoesNotThrow()
    {
        using var temp = new TempDirectory("safe-fs");
        var work = temp.CreateDirectory("work");
        var file = temp.WriteText("work/mix.wav", "x");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SafeFileSystem.TryDeleteDirectory(work);
            Assert.True(File.Exists(file));
        }

        SafeFileSystem.TryDeleteDirectory(work);
        Assert.False(Directory.Exists(work));
    }

    private static void CreateJunction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J failed: {error}");
    }
}
