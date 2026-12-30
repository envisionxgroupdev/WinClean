using WinClean.Helpers;

namespace WinClean.Models;

public sealed class CleanupCategory : ObservableObject
{
    private bool _isSelected = true;
    private long _estimatedBytes;
    private int _fileCount;
    private string _statusText = "Aguardando análise";
    private bool _isBusy;
    private long _lastFreedBytes;
    private int _skippedFiles;
    private bool _accessRestricted;

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string IconGlyph { get; init; }
    public bool RequiresAdmin { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public long EstimatedBytes
    {
        get => _estimatedBytes;
        set
        {
            if (SetProperty(ref _estimatedBytes, value))
            {
                OnPropertyChanged(nameof(EstimatedSizeFormatted));
            }
        }
    }

    public int FileCount
    {
        get => _fileCount;
        set
        {
            if (SetProperty(ref _fileCount, value))
            {
                OnPropertyChanged(nameof(FileCountFormatted));
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public long LastFreedBytes
    {
        get => _lastFreedBytes;
        set => SetProperty(ref _lastFreedBytes, value);
    }

    public int SkippedFiles
    {
        get => _skippedFiles;
        set => SetProperty(ref _skippedFiles, value);
    }

    public bool AccessRestricted
    {
        get => _accessRestricted;
        set => SetProperty(ref _accessRestricted, value);
    }

    public string EstimatedSizeFormatted => ByteSizeFormatter.Format(EstimatedBytes);
    public string FileCountFormatted => FileCount == 1 ? "1 item" : $"{FileCount:N0} itens";
}

public sealed record CleanupResult(
    string CategoryId,
    string CategoryName,
    long FreedBytes,
    int DeletedFiles,
    int SkippedFiles,
    bool AccessRestricted);

public sealed record ScanSummary(
    long TotalBytes,
    int TotalFiles,
    int RestrictedCategories);

public sealed record SystemSnapshot(
    long TotalRamBytes,
    long AvailableRamBytes,
    double UsedRamPercent,
    long SystemDriveFreeBytes,
    long SystemDriveTotalBytes,
    double UsedDiskPercent,
    string UptimeFormatted,
    bool IsAdministrator,
    string OsDescription);
