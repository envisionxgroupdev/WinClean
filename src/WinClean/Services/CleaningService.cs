using System.IO;
using System.Runtime.InteropServices;
using WinClean.Helpers;
using WinClean.Models;

namespace WinClean.Services;

public sealed record DirectoryTarget(string Path, string SearchPattern = "*", bool Recursive = true, bool DeleteEmptySubdirectories = true);

public sealed class CleaningService
{
    public const string UserTempId = "user_temp";
    public const string WindowsTempId = "win_temp";
    public const string PrefetchId = "prefetch";
    public const string RecycleBinId = "recycle_bin";
    public const string LogsDumpsId = "logs_dumps";
    public const string ThumbnailsId = "thumbnails";

    public List<CleanupCategory> CreateDefaultCategories()
    {
        return
        [
            new CleanupCategory
            {
                Id = UserTempId,
                Name = "Temporários do Usuário",
                Description = "Arquivos temporários gerados por aplicativos em %TEMP%.",
                IconGlyph = "\uE74D",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = WindowsTempId,
                Name = "Temporários do Windows",
                Description = "Arquivos temporários do sistema em C:\\Windows\\Temp.",
                IconGlyph = "\uE770",
                RequiresAdmin = true,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = PrefetchId,
                Name = "Cache Prefetch",
                Description = "Dados antigos de pré-carregamento em C:\\Windows\\Prefetch.",
                IconGlyph = "\uE945",
                RequiresAdmin = true,
                IsSelected = false
            },
            new CleanupCategory
            {
                Id = RecycleBinId,
                Name = "Lixeira do Windows",
                Description = "Esvazia arquivos excluídos que ainda ocupam espaço em disco.",
                IconGlyph = "\uE74D",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = LogsDumpsId,
                Name = "Logs e Relatórios de Erro",
                Description = "Relatórios antigos do Windows Error Reporting e dumps de falha.",
                IconGlyph = "\uE9F9",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = ThumbnailsId,
                Name = "Cache de Miniaturas",
                Description = "Arquivos de cache de miniaturas e ícones do Windows Explorer.",
                IconGlyph = "\uEB9F",
                RequiresAdmin = false,
                IsSelected = true
            }
        ];
    }

    public IReadOnlyList<DirectoryTarget> GetTargetsForCategory(string categoryId)
    {
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        return categoryId switch
        {
            UserTempId => [new DirectoryTarget(Path.GetTempPath(), "*", Recursive: true, DeleteEmptySubdirectories: true)],
            WindowsTempId => [new DirectoryTarget(Path.Combine(windowsDir, "Temp"), "*", Recursive: true, DeleteEmptySubdirectories: true)],
            PrefetchId => [new DirectoryTarget(Path.Combine(windowsDir, "Prefetch"), "*.pf", Recursive: false, DeleteEmptySubdirectories: false)],
            LogsDumpsId =>
            [
                new DirectoryTarget(Path.Combine(localAppData, "CrashDumps"), "*", Recursive: true, DeleteEmptySubdirectories: true),
                new DirectoryTarget(Path.Combine(windowsDir, "Minidump"), "*.dmp", Recursive: false, DeleteEmptySubdirectories: false),
                new DirectoryTarget(Path.Combine(commonAppData, "Microsoft", "Windows", "WER", "ReportArchive"), "*", Recursive: true, DeleteEmptySubdirectories: true),
                new DirectoryTarget(Path.Combine(commonAppData, "Microsoft", "Windows", "WER", "ReportQueue"), "*", Recursive: true, DeleteEmptySubdirectories: true)
            ],
            ThumbnailsId =>
            [
                new DirectoryTarget(Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "thumbcache_*.db", Recursive: false, DeleteEmptySubdirectories: false),
                new DirectoryTarget(Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "iconcache_*.db", Recursive: false, DeleteEmptySubdirectories: false)
            ],
            _ => []
        };
    }

    public Task<(long Bytes, int FileCount, bool AccessRestricted)> ScanCategoryAsync(
        string categoryId,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (categoryId == RecycleBinId)
            {
                var (rbBytes, rbCount) = QueryRecycleBin();
                return (rbBytes, rbCount, false);
            }

            long totalBytes = 0;
            int totalFiles = 0;
            bool restricted = false;

            foreach (var target in GetTargetsForCategory(categoryId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (bytes, count, wasRestricted) = ScanDirectory(target, cancellationToken);
                totalBytes += bytes;
                totalFiles += count;
                restricted |= wasRestricted;
            }

            return (totalBytes, totalFiles, restricted);
        }, cancellationToken);
    }

    public Task<CleanupResult> CleanCategoryAsync(
        CleanupCategory category,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (category.Id == RecycleBinId)
            {
                var (rbBytes, rbCount) = QueryRecycleBin();
                if (rbCount == 0 && rbBytes == 0)
                {
                    return new CleanupResult(category.Id, category.Name, 0, 0, 0, false);
                }

                var emptied = EmptyRecycleBin();
                return emptied
                    ? new CleanupResult(category.Id, category.Name, rbBytes, rbCount, 0, false)
                    : new CleanupResult(category.Id, category.Name, 0, 0, rbCount, false);
            }

            long freedBytes = 0;
            int deletedFiles = 0;
            int skippedFiles = 0;
            bool restricted = false;

            foreach (var target in GetTargetsForCategory(category.Id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (freed, deleted, skipped, wasRestricted) = CleanDirectory(target, cancellationToken);
                freedBytes += freed;
                deletedFiles += deleted;
                skippedFiles += skipped;
                restricted |= wasRestricted;
            }

            return new CleanupResult(category.Id, category.Name, freedBytes, deletedFiles, skippedFiles, restricted);
        }, cancellationToken);
    }

    public (long Bytes, int FileCount, bool AccessRestricted) ScanDirectory(
        DirectoryTarget target,
        CancellationToken cancellationToken = default)
    {
        if (!SafePathGuard.IsSafeTargetDirectory(target.Path) || !Directory.Exists(target.Path))
            return (0, 0, false);

        long totalBytes = 0;
        int fileCount = 0;
        bool restricted = false;

        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(target.Path));

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();

            if (SafePathGuard.IsReparsePoint(currentDir))
                continue;

            FileInfo[] files;
            try
            {
                files = currentDir.GetFiles(target.SearchPattern, SearchOption.TopDirectoryOnly);
            }
            catch (UnauthorizedAccessException)
            {
                restricted = true;
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (SafePathGuard.IsReparsePoint(file)) continue;

                try
                {
                    totalBytes += file.Length;
                    fileCount++;
                }
                catch
                {
                    // Skip files that disappeared or cannot be stat'd
                }
            }

            if (!target.Recursive) continue;

            try
            {
                foreach (var subDir in currentDir.GetDirectories())
                {
                    if (!SafePathGuard.IsReparsePoint(subDir))
                    {
                        stack.Push(subDir);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                restricted = true;
            }
            catch (IOException)
            {
                // Ignore inaccessible subdirectories
            }
        }

        return (totalBytes, fileCount, restricted);
    }

    public (long FreedBytes, int DeletedFiles, int SkippedFiles, bool AccessRestricted) CleanDirectory(
        DirectoryTarget target,
        CancellationToken cancellationToken = default)
    {
        if (!SafePathGuard.IsSafeTargetDirectory(target.Path) || !Directory.Exists(target.Path))
            return (0, 0, 0, false);

        long freedBytes = 0;
        int deletedFiles = 0;
        int skippedFiles = 0;
        bool restricted = false;

        var dirsToVisit = new Stack<DirectoryInfo>();
        var visitedSubDirs = new List<DirectoryInfo>();
        var rootDir = new DirectoryInfo(target.Path);
        dirsToVisit.Push(rootDir);

        while (dirsToVisit.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = dirsToVisit.Pop();

            if (SafePathGuard.IsReparsePoint(currentDir))
                continue;

            FileInfo[] files;
            try
            {
                files = currentDir.GetFiles(target.SearchPattern, SearchOption.TopDirectoryOnly);
            }
            catch (UnauthorizedAccessException)
            {
                restricted = true;
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (SafePathGuard.IsReparsePoint(file)) continue;

                try
                {
                    long length = file.Length;
                    if ((file.Attributes & FileAttributes.ReadOnly) != 0)
                    {
                        file.Attributes &= ~FileAttributes.ReadOnly;
                    }

                    file.Delete();
                    freedBytes += length;
                    deletedFiles++;
                }
                catch (UnauthorizedAccessException)
                {
                    skippedFiles++;
                    restricted = true;
                }
                catch (IOException)
                {
                    // File is currently locked/in-use by Windows or another app
                    skippedFiles++;
                }
            }

            if (!target.Recursive) continue;

            try
            {
                foreach (var subDir in currentDir.GetDirectories())
                {
                    if (!SafePathGuard.IsReparsePoint(subDir))
                    {
                        dirsToVisit.Push(subDir);
                        visitedSubDirs.Add(subDir);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                restricted = true;
            }
            catch (IOException)
            {
                // Ignore
            }
        }

        if (target.DeleteEmptySubdirectories)
        {
            // Delete deepest subdirectories first, never deleting rootDir itself
            for (int i = visitedSubDirs.Count - 1; i >= 0; i--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dir = visitedSubDirs[i];
                try
                {
                    if (dir.Exists && !SafePathGuard.IsReparsePoint(dir) &&
                        !Directory.EnumerateFileSystemEntries(dir.FullName).Any())
                    {
                        dir.Delete(false);
                    }
                }
                catch
                {
                    // Ignore locked/non-empty dirs
                }
            }
        }

        return (freedBytes, deletedFiles, skippedFiles, restricted);
    }

    private static (long Bytes, int ItemCount) QueryRecycleBin()
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>()
            };

            int hr = NativeMethods.SHQueryRecycleBin(null, ref info);
            if (hr == 0)
            {
                int count = info.i64NumItems > int.MaxValue ? int.MaxValue : (int)Math.Max(0, info.i64NumItems);
                return (Math.Max(0, info.i64Size), count);
            }
        }
        catch
        {
            // Fallback
        }

        return (0, 0);
    }

    private static bool EmptyRecycleBin()
    {
        try
        {
            uint flags = NativeMethods.SHERB_NOCONFIRMATION
                       | NativeMethods.SHERB_NOPROGRESSUI
                       | NativeMethods.SHERB_NOSOUND;
            int hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null, flags);
            // S_OK (0) or E_UNEXPECTED (-2147418113) when already empty
            return hr == 0 || hr == unchecked((int)0x8000FFFF);
        }
        catch
        {
            return false;
        }
    }
}
