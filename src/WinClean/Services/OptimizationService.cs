using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using WinClean.Helpers;
using WinClean.Models;

namespace WinClean.Services;

public sealed record OptimizationResult(bool Success, string Summary);

public sealed class OptimizationService
{
    public bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public SystemSnapshot GetSystemSnapshot()
    {
        long totalRam = 0;
        long availRam = 0;
        double usedRamPct = 0;

        var memStatus = new NativeMethods.MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
        };

        if (NativeMethods.GlobalMemoryStatusEx(ref memStatus))
        {
            totalRam = (long)memStatus.ullTotalPhys;
            availRam = (long)memStatus.ullAvailPhys;
            usedRamPct = totalRam > 0 ? Math.Round((double)(totalRam - availRam) / totalRam * 100.0, 1) : 0;
        }

        long driveFree = 0;
        long driveTotal = 0;
        double usedDiskPct = 0;

        try
        {
            var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(sysRoot);
            if (drive.IsReady)
            {
                driveFree = drive.AvailableFreeSpace;
                driveTotal = drive.TotalSize;
                usedDiskPct = driveTotal > 0 ? Math.Round((double)(driveTotal - driveFree) / driveTotal * 100.0, 1) : 0;
            }
        }
        catch
        {
            // Ignore drive access errors
        }

        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var uptimeText = uptime.Days > 0
            ? $"{uptime.Days}d {uptime.Hours}h {uptime.Minutes}m"
            : $"{uptime.Hours}h {uptime.Minutes}m";

        return new SystemSnapshot(
            TotalRamBytes: totalRam,
            AvailableRamBytes: availRam,
            UsedRamPercent: usedRamPct,
            SystemDriveFreeBytes: driveFree,
            SystemDriveTotalBytes: driveTotal,
            UsedDiskPercent: usedDiskPct,
            UptimeFormatted: uptimeText,
            IsAdministrator: IsAdministrator(),
            OsDescription: RuntimeInformation.OSDescription.Trim());
    }

    public async Task<OptimizationResult> FlushDnsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "ipconfig.exe",
                Arguments = "/flushdns",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process is null)
                return new OptimizationResult(false, "Não foi possível iniciar ipconfig.");

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = await process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode == 0)
            {
                return new OptimizationResult(true, "Cache DNS limpo com sucesso.");
            }

            var detail = string.IsNullOrWhiteSpace(error) ? output.Trim() : error.Trim();
            return new OptimizationResult(false, $"Falha ao limpar DNS: {detail}");
        }
        catch (Exception ex)
        {
            return new OptimizationResult(false, $"Erro ao limpar cache DNS: {ex.Message}");
        }
    }

    public Task<OptimizationResult> OptimizeMemoryAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var before = GetSystemSnapshot().AvailableRamBytes;
            int optimizedCount = 0;

            foreach (var proc in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (proc.Id <= 4) continue;
                    if (NativeMethods.EmptyWorkingSet(proc.Handle))
                    {
                        optimizedCount++;
                    }
                }
                catch
                {
                    // Expected for protected/system processes
                }
                finally
                {
                    proc.Dispose();
                }
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();

            var after = GetSystemSnapshot().AvailableRamBytes;
            var freed = Math.Max(0, after - before);

            var msg = freed > 0
                ? $"Memória otimizada em {optimizedCount} processos (+{ByteSizeFormatter.Format(freed)} de RAM livre)."
                : $"Memória otimizada em {optimizedCount} processos.";

            return new OptimizationResult(true, msg);
        }, cancellationToken);
    }

    public async Task<OptimizationResult> RestartExplorerAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("explorer"))
            {
                try
                {
                    proc.Kill(entireProcessTree: false);
                    await proc.WaitForExitAsync(cancellationToken);
                }
                catch
                {
                    // Ignore if already exited
                }
                finally
                {
                    proc.Dispose();
                }
            }

            await Task.Delay(500, cancellationToken);

            // Windows usually auto-restarts explorer, start it explicitly if not back yet
            if (Process.GetProcessesByName("explorer").Length == 0)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    UseShellExecute = true
                });
            }

            return new OptimizationResult(true, "Windows Explorer reiniciado e cache visual atualizado.");
        }
        catch (Exception ex)
        {
            return new OptimizationResult(false, $"Não foi possível reiniciar o Explorer: {ex.Message}");
        }
    }

    public bool TryRestartAsAdministrator()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return false;

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });

            return true;
        }
        catch
        {
            // User cancelled UAC prompt
            return false;
        }
    }
}
