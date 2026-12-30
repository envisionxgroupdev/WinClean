using System.Diagnostics;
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
    public const string RecycleBinId = "recycle_bin";
    public const string BrowserCacheId = "browser_cache";
    public const string DirectXCacheId = "directx_cache";
    public const string ThumbnailsId = "thumbnails";
    public const string LogsDumpsId = "logs_dumps";
    public const string WindowsUpdateCacheId = "windows_update_cache";
    public const string PrefetchId = "prefetch";

    public List<CleanupCategory> CreateDefaultCategories()
    {
        return
        [
            new CleanupCategory
            {
                Id = UserTempId,
                Name = "Temporários do Usuário",
                Description = "Arquivos temporários de aplicativos em %TEMP%.",
                IconGlyph = "\uE74D",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = RecycleBinId,
                Name = "Lixeira do Windows",
                Description = "Esvazia permanentemente todos os arquivos da Lixeira em todos os discos.",
                IconGlyph = "\uE74D",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = BrowserCacheId,
                Name = "Cache de Navegadores",
                Description = "Cache seguro de Chrome, Edge, Brave, Opera e Firefox (preserva logins e favoritos).",
                IconGlyph = "\uE774",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = DirectXCacheId,
                Name = "Cache de Shaders (DirectX / GPU)",
                Description = "Shaders compilados antigos do Windows, NVIDIA e AMD.",
                IconGlyph = "\uE7FC",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = ThumbnailsId,
                Name = "Cache de Miniaturas e Ícones",
                Description = "Arquivos de cache visual do Windows Explorer.",
                IconGlyph = "\uEB9F",
                RequiresAdmin = false,
                IsSelected = true
            },
            new CleanupCategory
            {
                Id = LogsDumpsId,
                Name = "Logs e Relatórios de Erro",
                Description = "Dumps de falha e relatórios antigos do Windows Error Reporting.",
                IconGlyph = "\uE9F9",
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
                Id = WindowsUpdateCacheId,
                Name = "Cache do Windows Update",
                Description = "Downloads antigos de atualizações já instaladas em SoftwareDistribution.",
                IconGlyph = "\uE895",
                RequiresAdmin = true,
                IsSelected = false
            },
            new CleanupCategory
            {
                Id = PrefetchId,
                Name = "Cache Prefetch",
                Description = "Dados antigos de pré-carregamento em C:\\Windows\\Prefetch.",
                IconGlyph = "\uE945",
                RequiresAdmin = true,
                IsSelected = false
            }
        ];
    }

    public IReadOnlyList<DirectoryTarget> GetTargetsForCategory(string categoryId)
    {
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        return categoryId switch
        {
            UserTempId => [new DirectoryTarget(Path.GetTempPath(), "*", Recursive: true, DeleteEmptySubdirectories: true)],
            WindowsTempId => [new DirectoryTarget(Path.Combine(windowsDir, "Temp"), "*", Recursive: true, DeleteEmptySubdirectories: true)],
            WindowsUpdateCacheId => [new DirectoryTarget(Path.Combine(windowsDir, "SoftwareDistribution", "Download"), "*", Recursive: true, DeleteEmptySubdirectories: true)],
            PrefetchId => [new DirectoryTarget(Path.Combine(windowsDir, "Prefetch"), "*.pf", Recursive: false, DeleteEmptySubdirectories: false)],
            BrowserCacheId => BuildBrowserCacheTargets(localAppData, roamingAppData),
            DirectXCacheId =>
            [
                new DirectoryTarget(Path.Combine(localAppData, "D3DSCache"), "*", Recursive: true, DeleteEmptySubdirectories: true),
                new DirectoryTarget(Path.Combine(localAppData, "NVIDIA", "DXCache"), "*", Recursive: true, DeleteEmptySubdirectories: true),
                new DirectoryTarget(Path.Combine(localAppData, "NVIDIA", "GLCache"), "*", Recursive: true, DeleteEmptySubdirectories: true),
                new DirectoryTarget(Path.Combine(localAppData, "AMD", "DxCache"), "*", Recursive: true, DeleteEmptySubdirectories: true)
            ],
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

    private static IReadOnlyList<DirectoryTarget> BuildBrowserCacheTargets(string localAppData, string roamingAppData)
    {
        var targets = new List<DirectoryTarget>();

        // Chromium-based browsers (only cache directories — never touches logins, cookies, bookmarks or history)
        string[] chromiumUserDataRoots =
        [
            Path.Combine(localAppData, "Google", "Chrome", "User Data"),
            Path.Combine(localAppData, "Microsoft", "Edge", "User Data"),
            Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"),
            Path.Combine(localAppData, "Vivaldi", "User Data")
        ];

        foreach (var root in chromiumUserDataRoots)
        {
            if (!Directory.Exists(root)) continue;

            var profileDirs = new List<string>();
            var defaultProfile = Path.Combine(root, "Default");
            if (Directory.Exists(defaultProfile)) profileDirs.Add(defaultProfile);

            try
            {
                profileDirs.AddRange(Directory.GetDirectories(root, "Profile *"));
            }
            catch
            {
                // Ignore enumeration issues
            }

            foreach (var profile in profileDirs)
            {
                targets.Add(new DirectoryTarget(Path.Combine(profile, "Cache", "Cache_Data"), "*", Recursive: true, DeleteEmptySubdirectories: true));
                targets.Add(new DirectoryTarget(Path.Combine(profile, "Code Cache"), "*", Recursive: true, DeleteEmptySubdirectories: true));
                targets.Add(new DirectoryTarget(Path.Combine(profile, "GPUCache"), "*", Recursive: true, DeleteEmptySubdirectories: true));
            }
        }

        // Opera / Opera GX cache
        string[] operaCacheRoots =
        [
            Path.Combine(localAppData, "Opera Software", "Opera Stable", "Cache", "Cache_Data"),
            Path.Combine(localAppData, "Opera Software", "Opera GX Stable", "Cache", "Cache_Data")
        ];
        foreach (var dir in operaCacheRoots)
        {
            if (Directory.Exists(dir))
            {
                targets.Add(new DirectoryTarget(dir, "*", Recursive: true, DeleteEmptySubdirectories: true));
            }
        }

        // Firefox cache2
        var ffProfilesRoot = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ffProfilesRoot))
        {
            try
            {
                foreach (var profile in Directory.GetDirectories(ffProfilesRoot))
                {
                    targets.Add(new DirectoryTarget(Path.Combine(profile, "cache2"), "*", Recursive: true, DeleteEmptySubdirectories: true));
                }
            }
            catch
            {
                // Ignore
            }
        }

        // Discard unused parameter warning if roaming isn't needed for cache
        _ = roamingAppData;
        return targets;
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
                return CleanRecycleBin(category);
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

    private static CleanupResult CleanRecycleBin(CleanupCategory category)
    {
        var (beforeBytes, beforeCount) = QueryRecycleBin();

        // Always execute empty even if QueryRecycleBin reported 0 (covers multi-volume / shell edge cases)
        EmptyRecycleBinAllDrives();

        var (afterBytes, afterCount) = QueryRecycleBin();

        // Fallback via PowerShell Clear-RecycleBin if shell API left anything behind
        if (afterCount > 0 || afterBytes > 0)
        {
            TryClearRecycleBinViaPowerShell();
            (afterBytes, afterCount) = QueryRecycleBin();
        }

        long freedBytes = Math.Max(0, beforeBytes - afterBytes);
        int deletedItems = Math.Max(0, beforeCount - afterCount);
        int skippedItems = Math.Max(0, afterCount);

        return new CleanupResult(category.Id, category.Name, freedBytes, deletedItems, skippedItems, false);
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
                    if ((file.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
                    {
                        file.Attributes = FileAttributes.Normal;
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
                        if ((dir.Attributes & FileAttributes.ReadOnly) != 0)
                        {
                            dir.Attributes &= ~FileAttributes.ReadOnly;
                        }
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

    public static (long Bytes, int ItemCount) QueryRecycleBin()
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>()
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
            // Fallback to per-drive query
        }

        long totalBytes = 0;
        long totalItems = 0;

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
            try
            {
                var info = new NativeMethods.SHQUERYRBINFO
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>()
                };
                if (NativeMethods.SHQueryRecycleBin(drive.Name, ref info) == 0)
                {
                    totalBytes += Math.Max(0, info.i64Size);
                    totalItems += Math.Max(0, info.i64NumItems);
                }
            }
            catch
            {
                // Ignore drive query failure
            }
        }

        return (totalBytes, totalItems > int.MaxValue ? int.MaxValue : (int)totalItems);
    }

    private static void EmptyRecycleBinAllDrives()
    {
        uint flags = NativeMethods.SHERB_NOCONFIRMATION
                   | NativeMethods.SHERB_NOPROGRESSUI
                   | NativeMethods.SHERB_NOSOUND;

        try
        {
            int hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null, flags);
            if (hr == 0) return;
        }
        catch
        {
            // Continue with per-drive attempt
        }

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
            try
            {
                NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, drive.Name, flags);
            }
            catch
            {
                // Ignore per-drive errors
            }
        }
    }

    private static void TryClearRecycleBinViaPowerShell()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Clear-RecycleBin -Force -ErrorAction SilentlyContinue\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            proc?.WaitForExit(10000);
        }
        catch
        {
            // Best-effort fallback
        }
    }
}
