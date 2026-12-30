using System.IO;
using System.Reflection;
using Velopack;
using Velopack.Sources;
using WinClean.Models;

namespace WinClean.Services;

public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    Downloading,
    ReadyToRestart,
    DevMode,
    Error
}

public sealed record UpdateStatusEventArgs(
    UpdateState State,
    string Message,
    string? TargetVersion = null,
    int DownloadProgress = 0,
    string? ReleaseNotes = null);

public sealed class UpdateService
{
    private readonly AppConfig _config;
    private UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;

    public event EventHandler<UpdateStatusEventArgs>? StatusChanged;

    public UpdateService(AppConfig config)
    {
        _config = config;
    }

    public string CurrentVersionDisplay
    {
        get
        {
            try
            {
                var mgr = TryCreateManager();
                if (mgr?.CurrentVersion is not null)
                {
                    return $"v{mgr.CurrentVersion}";
                }
            }
            catch
            {
                // Fallback to assembly version
            }

            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is not null ? $"v{v.Major}.{v.Minor}.{v.Build}" : "v1.0.0";
        }
    }

    public string ActiveSourceDescription
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_config.Update.LocalFeedPath))
                return $"Feed local: {_config.Update.LocalFeedPath}";

            return $"GitHub Releases: {_config.Update.GitHubRepoUrl}";
        }
    }

    public bool IsInstalledViaVelopack
    {
        get
        {
            try
            {
                return TryCreateManager()?.IsInstalled ?? false;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool HasPendingUpdate => _pendingUpdate is not null;

    public static bool IsPlaceholderRepo(string? repoUrl)
    {
        if (string.IsNullOrWhiteSpace(repoUrl)) return true;
        return repoUrl.Contains("SEU-USUARIO", StringComparison.OrdinalIgnoreCase);
    }

    public async Task CheckAndDownloadIfAvailableAsync(bool autoDownload, CancellationToken cancellationToken = default)
    {
        Emit(UpdateState.Checking, "Verificando novas versões...");

        try
        {
            var mgr = TryCreateManager();
            if (mgr is null)
            {
                Emit(UpdateState.Error, "Configure o repositório GitHub ou um feed local em appsettings.json para ativar o auto-update.");
                return;
            }

            if (!mgr.IsInstalled)
            {
                Emit(
                    UpdateState.DevMode,
                    "Modo desenvolvimento ativo. Instale pelo Setup.exe gerado pelo script de release para testar o auto-update completo.");
                return;
            }

            var updateInfo = await mgr.CheckForUpdatesAsync();
            cancellationToken.ThrowIfCancellationRequested();

            if (updateInfo is null)
            {
                _pendingUpdate = null;
                Emit(UpdateState.UpToDate, $"Você já está na versão mais recente ({CurrentVersionDisplay}).");
                return;
            }

            var newVersion = $"v{updateInfo.TargetFullRelease.Version}";
            var notes = updateInfo.TargetFullRelease.NotesMarkdown;
            _pendingUpdate = updateInfo;

            if (!autoDownload)
            {
                Emit(UpdateState.ReadyToRestart, $"Nova versão {newVersion} disponível!", newVersion, 0, notes);
                return;
            }

            Emit(UpdateState.Downloading, $"Nova versão {newVersion} encontrada! Baixando atualização...", newVersion, 0, notes);

            await mgr.DownloadUpdatesAsync(
                updateInfo,
                progress => Emit(
                    UpdateState.Downloading,
                    $"Baixando versão {newVersion}... ({progress}%)",
                    newVersion,
                    progress,
                    notes),
                cancellationToken);

            Emit(
                UpdateState.ReadyToRestart,
                $"Atualização {newVersion} baixada e pronta para instalar!",
                newVersion,
                100,
                notes);
        }
        catch (OperationCanceledException)
        {
            Emit(UpdateState.Idle, "Verificação de atualização cancelada.");
        }
        catch (Exception ex)
        {
            Emit(UpdateState.Error, $"Não foi possível verificar atualizações: {ex.Message}");
        }
    }

    public async Task DownloadPendingAndApplyAsync(CancellationToken cancellationToken = default)
    {
        if (_manager is null || _pendingUpdate is null) return;

        var newVersion = $"v{_pendingUpdate.TargetFullRelease.Version}";
        Emit(UpdateState.Downloading, $"Baixando versão {newVersion}...", newVersion, 0);

        await _manager.DownloadUpdatesAsync(
            _pendingUpdate,
            progress => Emit(UpdateState.Downloading, $"Baixando versão {newVersion}... ({progress}%)", newVersion, progress),
            cancellationToken);

        ApplyAndRestart();
    }

    public void ApplyAndRestart()
    {
        if (_manager is null || _pendingUpdate is null)
            return;

        _manager.ApplyUpdatesAndRestart(_pendingUpdate);
    }

    public void ApplyOnExit()
    {
        if (_manager is null || _pendingUpdate is null)
            return;

        _manager.WaitExitThenApplyUpdates(_pendingUpdate, silent: true, restart: false);
    }

    public void ResetSource()
    {
        _manager = null;
        _pendingUpdate = null;
    }

    private UpdateManager? TryCreateManager()
    {
        if (_manager is not null)
            return _manager;

        IUpdateSource? source = ResolveUpdateSource();
        if (source is null)
            return null;

        _manager = new UpdateManager(source);
        return _manager;
    }

    private IUpdateSource? ResolveUpdateSource()
    {
        var localFeed = _config.Update.LocalFeedPath?.Trim();
        if (!string.IsNullOrWhiteSpace(localFeed))
        {
            if (Uri.TryCreate(localFeed, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return new SimpleWebSource(localFeed);
            }

            if (Directory.Exists(localFeed))
            {
                return new SimpleFileSource(new DirectoryInfo(localFeed));
            }
        }

        var repoUrl = _config.Update.GitHubRepoUrl?.Trim();
        if (!IsPlaceholderRepo(repoUrl) &&
            Uri.TryCreate(repoUrl, UriKind.Absolute, out var ghUri) &&
            ghUri.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return new GithubSource(repoUrl!, accessToken: null, prerelease: _config.Update.IncludePrereleases);
        }

        return null;
    }

    private void Emit(
        UpdateState state,
        string message,
        string? targetVersion = null,
        int progress = 0,
        string? releaseNotes = null)
    {
        StatusChanged?.Invoke(this, new UpdateStatusEventArgs(state, message, targetVersion, progress, releaseNotes));
    }
}
