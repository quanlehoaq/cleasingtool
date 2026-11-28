using PCCleaner.Services;
using PCCleaner.ViewModels;

namespace PCCleaner.Models;

public sealed class DriveInfoItem
{
    public string Name { get; init; } = string.Empty;
    public string VolumeLabel { get; init; } = string.Empty;
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? Math.Round((double)UsedBytes / TotalBytes * 100.0, 1) : 0;

    public string DisplayName => string.IsNullOrWhiteSpace(VolumeLabel)
        ? $"Ổ đĩa ({Name.TrimEnd('\\')})"
        : $"{VolumeLabel} ({Name.TrimEnd('\\')})";

    public string SummaryText =>
        $"Còn trống {FormatHelper.FormatBytes(FreeBytes)} / {FormatHelper.FormatBytes(TotalBytes)} ({UsedPercent:0.#}% đã dùng)";

    public bool IsLowSpace => UsedPercent >= 85;
}

public sealed class LargeFileItem : ObservableObject
{
    private bool _isSelected;

    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DirectoryPath { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastModified { get; init; }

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

    public string SizeFormatted => FormatHelper.FormatBytes(SizeBytes);
    public string LastModifiedFormatted => LastModified.ToString("dd/MM/yyyy HH:mm");
}

public sealed class DuplicateFileItem : ObservableObject
{
    private bool _isSelected;

    public int GroupId { get; init; }
    public string GroupLabel => $"Nhóm #{GroupId} ({SizeFormatted})";
    public string Hash { get; init; } = string.Empty;
    public string ShortHash => Hash.Length >= 10 ? Hash[..10] : Hash;
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DirectoryPath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastModified { get; init; }
    public bool IsRecommendedKeep { get; init; }
    public string RoleLabel => IsRecommendedKeep ? "Bản gốc gợi ý" : "Bản sao";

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

    public string SizeFormatted => FormatHelper.FormatBytes(SizeBytes);
    public string LastModifiedFormatted => LastModified.ToString("dd/MM/yyyy HH:mm");
}

public sealed class LogEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string Level { get; init; } = "INFO";
    public string Message { get; init; } = string.Empty;
    public string Formatted => $"[{Timestamp:HH:mm:ss}] [{Level}] {Message}";
}
