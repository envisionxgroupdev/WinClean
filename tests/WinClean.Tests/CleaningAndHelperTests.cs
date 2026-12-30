using System.IO;
using System.Runtime.InteropServices;
using WinClean.Helpers;
using WinClean.Services;
using Xunit;

namespace WinClean.Tests;

public class ByteSizeFormatterTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(-10, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1,5 KB")]
    [InlineData(1048576, "1 MB")]
    public void Format_ReturnsExpectedPortugueseHumanReadableString(long input, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.Format(input));
    }
}

public class SafePathGuardTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\")]
    public void IsSafeTargetDirectory_RejectsEmptyOrDriveRoot(string? path)
    {
        Assert.False(SafePathGuard.IsSafeTargetDirectory(path));
    }

    [Fact]
    public void IsSafeTargetDirectory_RejectsCriticalSystemDirectories()
    {
        Assert.False(SafePathGuard.IsSafeTargetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.False(SafePathGuard.IsSafeTargetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.System)));
        Assert.False(SafePathGuard.IsSafeTargetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
        Assert.False(SafePathGuard.IsSafeTargetDirectory(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
    }

    [Fact]
    public void IsSafeTargetDirectory_AllowsTempSubdirectory()
    {
        var tempSub = Path.Combine(Path.GetTempPath(), "WinCleanGuardTest");
        Assert.True(SafePathGuard.IsSafeTargetDirectory(tempSub));
    }
}

public class CleaningServiceTests : IDisposable
{
    private readonly string _sandboxDir;
    private readonly CleaningService _service = new();

    public CleaningServiceTests()
    {
        _sandboxDir = Path.Combine(Path.GetTempPath(), $"WinCleanTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_sandboxDir);
    }

    [Fact]
    public void SHQueryRecycleBinStruct_HasNativeAlignedSizeForWindows()
    {
        int expectedSize = Environment.Is64BitProcess ? 24 : 20;
        Assert.Equal(expectedSize, Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>());

        var (bytes, count) = CleaningService.QueryRecycleBin();
        Assert.True(bytes >= 0);
        Assert.True(count >= 0);
    }

    [Fact]
    public void DefaultCategories_IncludeRecycleBinBrowserAndDirectXCaches()
    {
        var categories = _service.CreateDefaultCategories();
        Assert.Contains(categories, c => c.Id == CleaningService.RecycleBinId);
        Assert.Contains(categories, c => c.Id == CleaningService.BrowserCacheId);
        Assert.Contains(categories, c => c.Id == CleaningService.DirectXCacheId);
        Assert.Contains(categories, c => c.Id == CleaningService.WindowsUpdateCacheId);
    }

    [Fact]
    public void ScanAndCleanDirectory_RemovesMatchingFilesAndEmptySubdirsButPreservesRoot()
    {
        var subDir = Path.Combine(_sandboxDir, "nested");
        Directory.CreateDirectory(subDir);

        var f1 = Path.Combine(_sandboxDir, "a.tmp");
        var f2 = Path.Combine(subDir, "b.tmp");
        File.WriteAllBytes(f1, new byte[2048]);
        File.WriteAllBytes(f2, new byte[4096]);

        var target = new DirectoryTarget(_sandboxDir, "*.tmp", Recursive: true, DeleteEmptySubdirectories: true);

        var (scanBytes, scanCount, scanRestricted) = _service.ScanDirectory(target);
        Assert.Equal(6144, scanBytes);
        Assert.Equal(2, scanCount);
        Assert.False(scanRestricted);

        var (freed, deleted, skipped, cleanRestricted) = _service.CleanDirectory(target);
        Assert.Equal(6144, freed);
        Assert.Equal(2, deleted);
        Assert.Equal(0, skipped);
        Assert.False(cleanRestricted);

        Assert.True(Directory.Exists(_sandboxDir));
        Assert.False(File.Exists(f1));
        Assert.False(File.Exists(f2));
        Assert.False(Directory.Exists(subDir));
    }

    [Fact]
    public void CleanDirectory_SkipsLockedFilesWithoutThrowing()
    {
        var lockedPath = Path.Combine(_sandboxDir, "locked.tmp");
        var freePath = Path.Combine(_sandboxDir, "free.tmp");
        File.WriteAllBytes(lockedPath, new byte[1024]);
        File.WriteAllBytes(freePath, new byte[512]);

        using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var target = new DirectoryTarget(_sandboxDir, "*.tmp", Recursive: true, DeleteEmptySubdirectories: true);
        var (freed, deleted, skipped, _) = _service.CleanDirectory(target);

        Assert.Equal(512, freed);
        Assert.Equal(1, deleted);
        Assert.Equal(1, skipped);
        Assert.True(File.Exists(lockedPath));
        Assert.False(File.Exists(freePath));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_sandboxDir))
                Directory.Delete(_sandboxDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
