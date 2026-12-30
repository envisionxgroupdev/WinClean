using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WinClean.Helpers;
using WinClean.Models;
using WinClean.Services;

namespace WinClean;

public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly CleaningService _cleaningService;
    private readonly OptimizationService _optimizationService;
    private readonly UpdateService _updateService;
    private readonly DispatcherTimer _restartCountdownTimer;

    private int _restartSecondsRemaining;
    private bool _isOperationRunning;
    private bool _updatePostponed;
    private string? _pendingUpdateVersion;

    public ObservableCollection<CleanupCategory> Categories { get; } = [];

    public MainWindow()
    {
        InitializeComponent();

        _config = AppConfigStore.Load();
        _cleaningService = new CleaningService();
        _optimizationService = new OptimizationService();
        _updateService = new UpdateService(_config);

        _updateService.StatusChanged += UpdateService_StatusChanged;

        _restartCountdownTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _restartCountdownTimer.Tick += RestartCountdownTimer_Tick;

        foreach (var cat in _cleaningService.CreateDefaultCategories())
        {
            cat.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(CleanupCategory.IsSelected) && !_isOperationRunning)
                {
                    RecalculateSelectedTotals();
                }
            };
            Categories.Add(cat);
        }

        CategoriesList.ItemsSource = Categories;

        InitializeUiState();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private void InitializeUiState()
    {
        TxtVersionBadge.Text = _updateService.CurrentVersionDisplay;
        TxtUpdateSourceInfo.Text = _updateService.ActiveSourceDescription;

        ChkAutoCheck.IsChecked = _config.Update.AutoCheckOnStartup;
        ChkAutoInstall.IsChecked = _config.Update.AutoDownloadAndRestart;
        TxtGitHubUrl.Text = _config.Update.GitHubRepoUrl;
        TxtLocalFeed.Text = _config.Update.LocalFeedPath;

        bool isAdmin = _optimizationService.IsAdministrator();
        AdminBadge.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        BtnElevateAdmin.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

        HighlightNav(NavClean);
        RefreshSystemMetrics();
        AppendLog($"WinClean {_updateService.CurrentVersionDisplay} iniciado ({(isAdmin ? "Administrador" : "Usuário padrão")}).");
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Initial quick scan on startup so the user immediately sees reclaimable space
        await RunScanAsync();

        if (_config.Update.AutoCheckOnStartup)
        {
            _ = _updateService.CheckAndDownloadIfAvailableAsync(_config.Update.AutoDownloadAndRestart);
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _restartCountdownTimer.Stop();
        if (_updatePostponed && _updateService.HasPendingUpdate)
        {
            _updateService.ApplyOnExit();
        }
    }

    #region Navigation

    private void NavClean_Click(object sender, RoutedEventArgs e)
    {
        PanelClean.Visibility = Visibility.Visible;
        PanelOptimize.Visibility = Visibility.Collapsed;
        PanelUpdates.Visibility = Visibility.Collapsed;
        HighlightNav(NavClean);
    }

    private void NavOptimize_Click(object sender, RoutedEventArgs e)
    {
        PanelClean.Visibility = Visibility.Collapsed;
        PanelOptimize.Visibility = Visibility.Visible;
        PanelUpdates.Visibility = Visibility.Collapsed;
        HighlightNav(NavOptimize);
        RefreshSystemMetrics();
    }

    private void NavUpdates_Click(object sender, RoutedEventArgs e)
    {
        PanelClean.Visibility = Visibility.Collapsed;
        PanelOptimize.Visibility = Visibility.Collapsed;
        PanelUpdates.Visibility = Visibility.Visible;
        HighlightNav(NavUpdates);
    }

    private void HighlightNav(System.Windows.Controls.Button active)
    {
        var inactiveBg = Brushes.Transparent;
        var activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E293B"));
        var activeFg = Brushes.White;
        var inactiveFg = (Brush)FindResource("TextSecondary");

        foreach (var btn in new[] { NavClean, NavOptimize, NavUpdates })
        {
            btn.Background = btn == active ? activeBg : inactiveBg;
            btn.Foreground = btn == active ? activeFg : inactiveFg;
        }
    }

    #endregion

    #region Cleaning Actions

    private async void BtnScan_Click(object sender, RoutedEventArgs e)
    {
        await RunScanAsync();
    }

    private async Task RunScanAsync()
    {
        if (_isOperationRunning) return;

        SetBusy(true, "Analisando arquivos temporários e caches...");

        long grandTotalBytes = 0;
        int grandTotalFiles = 0;
        int restrictedCount = 0;

        try
        {
            foreach (var category in Categories)
            {
                category.IsBusy = true;
                category.StatusText = "Analisando...";

                var (bytes, count, restricted) = await _cleaningService.ScanCategoryAsync(category.Id);

                category.EstimatedBytes = bytes;
                category.FileCount = count;
                category.AccessRestricted = restricted;
                category.IsBusy = false;

                if (restricted && !_optimizationService.IsAdministrator())
                {
                    restrictedCount++;
                    category.StatusText = "Acesso parcial — ative o Modo Admin para limpeza completa";
                }
                else
                {
                    category.StatusText = count > 0 ? "Pronto para limpar" : "Já está limpo";
                }

                if (category.IsSelected)
                {
                    grandTotalBytes += bytes;
                    grandTotalFiles += count;
                }
            }

            TxtCleanHeadline.Text = "Espaço selecionado pronto para liberar";
            TxtTotalReclaimable.Text = ByteSizeFormatter.Format(grandTotalBytes);
            TxtTotalFiles.Text = grandTotalFiles == 1
                ? "1 item encontrado"
                : $"{grandTotalFiles:N0} itens encontrados";

            TxtLastCleanSummary.Text = restrictedCount > 0
                ? $"{restrictedCount} categoria(s) possuem pastas protegidas. Use 'Ativar Modo Admin' se desejar incluí-las."
                : "Análise concluída com segurança. Nenhum arquivo foi removido ainda.";

            AppendLog($"Análise concluída: {ByteSizeFormatter.Format(grandTotalBytes)} ({grandTotalFiles:N0} itens) selecionados.");
            SetBusy(false, "Análise concluída.");
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Erro na análise: {ex.Message}");
            AppendLog($"Erro na análise: {ex.Message}");
        }
    }

    private async void BtnClean_Click(object sender, RoutedEventArgs e)
    {
        if (_isOperationRunning) return;

        var selected = Categories.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(
                "Selecione ao menos uma categoria para limpar.",
                "WinClean",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        SetBusy(true, "Executando limpeza segura...");

        long totalFreed = 0;
        int totalDeleted = 0;
        int totalSkipped = 0;

        try
        {
            foreach (var category in selected)
            {
                category.IsBusy = true;
                category.StatusText = "Limpando...";

                var result = await _cleaningService.CleanCategoryAsync(category);
                totalFreed += result.FreedBytes;
                totalDeleted += result.DeletedFiles;
                totalSkipped += result.SkippedFiles;

                category.LastFreedBytes = result.FreedBytes;
                category.SkippedFiles = result.SkippedFiles;
                category.IsBusy = false;

                // Re-scan category so displayed residual size is accurate
                var (remainingBytes, remainingFiles, _) = await _cleaningService.ScanCategoryAsync(category.Id);
                category.EstimatedBytes = remainingBytes;
                category.FileCount = remainingFiles;

                category.StatusText = result.DeletedFiles > 0
                    ? $"Liberados {ByteSizeFormatter.Format(result.FreedBytes)} ({result.DeletedFiles:N0} removidos{(result.SkippedFiles > 0 ? $", {result.SkippedFiles} em uso" : "")})"
                    : (result.SkippedFiles > 0
                        ? $"{result.SkippedFiles} arquivo(s) em uso ou protegidos"
                        : "Já estava limpo");
            }

            TxtCleanHeadline.Text = "Limpeza concluída";
            TxtTotalReclaimable.Text = ByteSizeFormatter.Format(totalFreed);
            TxtTotalFiles.Text = $"liberados ({totalDeleted:N0} itens removidos)";
            TxtLastCleanSummary.Text = totalSkipped > 0
                ? $"{totalSkipped:N0} arquivo(s) em uso pelo Windows foram preservados com segurança."
                : "Todos os arquivos temporários selecionados foram removidos com sucesso.";

            AppendLog($"Limpeza finalizada: {ByteSizeFormatter.Format(totalFreed)} liberados, {totalDeleted:N0} removidos, {totalSkipped:N0} pulados.");
            RefreshSystemMetrics();
            SetBusy(false, $"Limpeza concluída — {ByteSizeFormatter.Format(totalFreed)} liberados.");
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Erro durante a limpeza: {ex.Message}");
            AppendLog($"Erro na limpeza: {ex.Message}");
        }
    }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var cat in Categories) cat.IsSelected = true;
        RecalculateSelectedTotals();
    }

    private void BtnDeselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var cat in Categories) cat.IsSelected = false;
        RecalculateSelectedTotals();
    }

    private void RecalculateSelectedTotals()
    {
        long totalBytes = Categories.Where(c => c.IsSelected).Sum(c => c.EstimatedBytes);
        int totalFiles = Categories.Where(c => c.IsSelected).Sum(c => c.FileCount);
        TxtTotalReclaimable.Text = ByteSizeFormatter.Format(totalBytes);
        TxtTotalFiles.Text = totalFiles == 1 ? "1 item selecionado" : $"{totalFiles:N0} itens selecionados";
    }

    #endregion

    #region Optimization Actions

    private void RefreshSystemMetrics()
    {
        var snap = _optimizationService.GetSystemSnapshot();
        TxtRamUsage.Text = $"{snap.UsedRamPercent:0.#}%";
        TxtRamDetail.Text = $"{ByteSizeFormatter.Format(snap.AvailableRamBytes)} livres de {ByteSizeFormatter.Format(snap.TotalRamBytes)}";

        TxtDiskUsage.Text = $"{snap.UsedDiskPercent:0.#}%";
        TxtDiskDetail.Text = $"{ByteSizeFormatter.Format(snap.SystemDriveFreeBytes)} livres de {ByteSizeFormatter.Format(snap.SystemDriveTotalBytes)}";

        TxtUptime.Text = snap.UptimeFormatted;
        TxtOsInfo.Text = snap.OsDescription;
    }

    private void BtnRefreshMetrics_Click(object sender, RoutedEventArgs e)
    {
        RefreshSystemMetrics();
        TxtStatusBar.Text = "Métricas do sistema atualizadas.";
    }

    private async void BtnFlushDns_Click(object sender, RoutedEventArgs e)
    {
        if (_isOperationRunning) return;
        SetBusy(true, "Limpando cache DNS...");
        var result = await _optimizationService.FlushDnsAsync();
        AppendLog(result.Summary);
        SetBusy(false, result.Summary);
    }

    private async void BtnOptimizeRam_Click(object sender, RoutedEventArgs e)
    {
        if (_isOperationRunning) return;
        SetBusy(true, "Otimizando memória RAM em espera...");
        var result = await _optimizationService.OptimizeMemoryAsync();
        RefreshSystemMetrics();
        AppendLog(result.Summary);
        SetBusy(false, result.Summary);
    }

    private async void BtnRestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (_isOperationRunning) return;
        SetBusy(true, "Reiniciando Windows Explorer...");
        var result = await _optimizationService.RestartExplorerAsync();
        AppendLog(result.Summary);
        SetBusy(false, result.Summary);
    }

    private void BtnElevateAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (_optimizationService.TryRestartAsAdministrator())
        {
            Application.Current.Shutdown();
        }
        else
        {
            TxtStatusBar.Text = "Elevação como Administrador cancelada.";
        }
    }

    #endregion

    #region Auto-Update Handling

    private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        _updatePostponed = false;
        _restartCountdownTimer.Stop();
        await _updateService.CheckAndDownloadIfAvailableAsync(_config.Update.AutoDownloadAndRestart);
    }

    private void BtnSaveUpdateConfig_Click(object sender, RoutedEventArgs e)
    {
        _config.Update.AutoCheckOnStartup = ChkAutoCheck.IsChecked == true;
        _config.Update.AutoDownloadAndRestart = ChkAutoInstall.IsChecked == true;
        _config.Update.GitHubRepoUrl = TxtGitHubUrl.Text.Trim();
        _config.Update.LocalFeedPath = TxtLocalFeed.Text.Trim();

        AppConfigStore.SaveUserOverrides(_config);
        _updateService.ResetSource();
        TxtUpdateSourceInfo.Text = _updateService.ActiveSourceDescription;
        TxtSaveFeedback.Text = "Configurações salvas!";
        AppendLog("Configurações de atualização salvas.");
    }

    private async void BtnUpdateNow_Click(object sender, RoutedEventArgs e)
    {
        _restartCountdownTimer.Stop();
        _updatePostponed = false;

        if (!_config.Update.AutoDownloadAndRestart && _updateService.HasPendingUpdate)
        {
            UpdateBannerText.Text = "Baixando e aplicando atualização...";
            await _updateService.DownloadPendingAndApplyAsync();
            return;
        }

        _updateService.ApplyAndRestart();
    }

    private void BtnUpdatePostpone_Click(object sender, RoutedEventArgs e)
    {
        _restartCountdownTimer.Stop();
        _updatePostponed = true;
        UpdateBanner.Visibility = Visibility.Collapsed;
        TxtStatusBar.Text = "Atualização adiada — será instalada automaticamente ao fechar o WinClean.";
        AppendLog("Atualização adiada pelo usuário (será aplicada ao sair).");
    }

    private void UpdateService_StatusChanged(object? sender, UpdateStatusEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            TxtUpdateStatusDetail.Text = e.Message;
            AppendLog($"[Update] {e.Message}");

            switch (e.State)
            {
                case UpdateState.Checking:
                    BtnCheckUpdates.IsEnabled = false;
                    break;

                case UpdateState.Downloading:
                    BtnCheckUpdates.IsEnabled = false;
                    _pendingUpdateVersion = e.TargetVersion;
                    UpdateBanner.Visibility = Visibility.Visible;
                    UpdateBannerText.Text = e.Message;
                    UpdateBannerProgress.Visibility = Visibility.Visible;
                    UpdateBannerProgress.Value = e.DownloadProgress;
                    BtnUpdateNow.Visibility = Visibility.Collapsed;
                    BtnUpdatePostpone.Visibility = Visibility.Collapsed;
                    break;

                case UpdateState.ReadyToRestart:
                    BtnCheckUpdates.IsEnabled = true;
                    _pendingUpdateVersion = e.TargetVersion ?? "nova versão";
                    UpdateBanner.Visibility = Visibility.Visible;
                    UpdateBannerProgress.Visibility = Visibility.Collapsed;
                    BtnUpdateNow.Visibility = Visibility.Visible;
                    BtnUpdatePostpone.Visibility = Visibility.Visible;

                    if (_config.Update.AutoDownloadAndRestart && !_updatePostponed)
                    {
                        _restartSecondsRemaining = _config.Update.RestartDelaySeconds;
                        UpdateBannerText.Text = $"Atualização {_pendingUpdateVersion} pronta! Reiniciando automaticamente em {_restartSecondsRemaining}s...";
                        _restartCountdownTimer.Start();
                    }
                    else
                    {
                        UpdateBannerText.Text = $"Nova versão {_pendingUpdateVersion} disponível para instalar!";
                    }
                    break;

                case UpdateState.UpToDate:
                case UpdateState.DevMode:
                case UpdateState.Error:
                case UpdateState.Idle:
                    BtnCheckUpdates.IsEnabled = true;
                    if (e.State != UpdateState.ReadyToRestart)
                    {
                        UpdateBannerProgress.Visibility = Visibility.Collapsed;
                    }
                    break;
            }
        });
    }

    private void RestartCountdownTimer_Tick(object? sender, EventArgs e)
    {
        // Pause automatic restart if a cleaning operation is currently in progress
        if (_isOperationRunning)
        {
            UpdateBannerText.Text = $"Atualização {_pendingUpdateVersion} pronta! Aguardando término da limpeza...";
            return;
        }

        _restartSecondsRemaining--;
        if (_restartSecondsRemaining <= 0)
        {
            _restartCountdownTimer.Stop();
            UpdateBannerText.Text = $"Aplicando atualização {_pendingUpdateVersion} e reiniciando...";
            _updateService.ApplyAndRestart();
        }
        else
        {
            UpdateBannerText.Text = $"Atualização {_pendingUpdateVersion} pronta! Reiniciando automaticamente em {_restartSecondsRemaining}s...";
        }
    }

    #endregion

    #region Helpers

    private void SetBusy(bool busy, string statusMessage)
    {
        _isOperationRunning = busy;
        BtnScan.IsEnabled = !busy;
        BtnClean.IsEnabled = !busy;
        BtnFlushDns.IsEnabled = !busy;
        BtnOptimizeRam.IsEnabled = !busy;
        BtnRestartExplorer.IsEnabled = !busy;
        GlobalProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        TxtStatusBar.Text = statusMessage;
    }

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        TxtActivityLog.AppendText(line);
        TxtActivityLog.ScrollToEnd();
    }

    #endregion
}
