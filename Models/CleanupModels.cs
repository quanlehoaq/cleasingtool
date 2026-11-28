using PCCleaner.Services;
using PCCleaner.ViewModels;

namespace PCCleaner.Models;

public enum CleanupCategory
{
    SystemJunk,
    RecycleBin,
    BrowserCache,
    DevAppCache
}

public sealed class PathRule
{
    public string PathPattern { get; init; } = string.Empty;
    public string SearchPattern { get; init; } = "*";
    public bool Recursive { get; init; } = true;
}

public sealed class CleanupTarget : ObservableObject
{
    private bool _isSelected = true;
    private long _sizeBytes;
    private int _fileCount;
    private string _status = "Chưa quét";
    private bool _isScanned;

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public CleanupCategory Category { get; init; }
    public bool RequiresAdmin { get; init; }
    public bool IsRecycleBin { get; init; }
    public List<PathRule> Rules { get; init; } = [];

    public List<string> ScannedFiles { get; } = [];
    public List<string> ScannedDirectories { get; } = [];

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectionChanged;

    public long SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (SetProperty(ref _sizeBytes, value))
                OnPropertyChanged(nameof(SizeFormatted));
        }
    }

    public int FileCount
    {
        get => _fileCount;
        set
        {
            if (SetProperty(ref _fileCount, value))
                OnPropertyChanged(nameof(FileCountFormatted));
        }
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public bool IsScanned
    {
        get => _isScanned;
        set => SetProperty(ref _isScanned, value);
    }

    public string CategoryName => Category switch
    {
        CleanupCategory.SystemJunk => "File rác hệ thống",
        CleanupCategory.RecycleBin => "Thùng rác",
        CleanupCategory.BrowserCache => "Cache trình duyệt",
        CleanupCategory.DevAppCache => "Cache lập trình & Ứng dụng",
        _ => "Khác"
    };

    public string SizeFormatted => FormatHelper.FormatBytes(SizeBytes);
    public string FileCountFormatted => $"{FileCount:N0} mục";

    public void ResetScan()
    {
        ScannedFiles.Clear();
        ScannedDirectories.Clear();
        SizeBytes = 0;
        FileCount = 0;
        IsScanned = false;
        Status = "Chưa quét";
    }
}

public sealed class CleanResult
{
    public int DeletedFiles { get; set; }
    public int DeletedDirectories { get; set; }
    public int SkippedFiles { get; set; }
    public long FreedBytes { get; set; }
    public List<string> Warnings { get; } = [];
}

public sealed class ScanProgressInfo
{
    public string CurrentItem { get; init; } = string.Empty;
    public int Percent { get; init; }
    public long FoundBytes { get; init; }
    public int FoundCount { get; init; }
}
