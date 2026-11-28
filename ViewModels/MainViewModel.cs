using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using Microsoft.Win32;
using PCCleaner.Models;
using PCCleaner.Services;

namespace PCCleaner.ViewModels;

public sealed class SizeOption
{
    public string Label { get; init; } = string.Empty;
    public long Bytes { get; init; }
}

public sealed class MainViewModel : ObservableObject
{
    private readonly DriveService _driveService = new();
    private readonly RecycleBinService _recycleBinService = new();
    private readonly JunkScannerService _junkScannerService;
    private readonly LargeFileScannerService _largeFileScannerService = new();
    private readonly DuplicateScannerService _duplicateScannerService = new();

    private CancellationTokenSource? _cts;

    private int _selectedTabIndex;
    private bool _isBusy;
    private int _progressPercent;
    private bool _isIndeterminate;
    private string _statusMessage = "Sẵn sàng. Nhấn 'Quét rác' để kiểm tra dung lượng có thể giải phóng.";
    private long _sessionFreedBytes;

    // Large file tab state
    private string _largeScanPath;
    private SizeOption _selectedLargeMinSize;
    private string _largeExtensionFilter = string.Empty;
    private bool _skipSystemFoldersLarge = true;
    private bool _sendToRecycleBinLarge = true;

    // Duplicate tab state
    private string _duplicateScanPath;
    private SizeOption _selectedDupMinSize;
    private bool _skipSystemFoldersDup = true;
    private bool _sendToRecycleBinDup = true;

    public MainViewModel()
    {
        _junkScannerService = new JunkScannerService(_recycleBinService);

        IsAdministrator = FormatHelper.IsAdministrator();

        LargeSizeOptions =
        [
            new SizeOption { Label = "≥ 50 MB", Bytes = 50L * 1024 * 1024 },
            new SizeOption { Label = "≥ 100 MB", Bytes = 100L * 1024 * 1024 },
            new SizeOption { Label = "≥ 250 MB", Bytes = 250L * 1024 * 1024 },
            new SizeOption { Label = "≥ 500 MB", Bytes = 500L * 1024 * 1024 },
            new SizeOption { Label = "≥ 1 GB", Bytes = 1024L * 1024 * 1024 }
        ];
        _selectedLargeMinSize = LargeSizeOptions[1]; // 100 MB default

        DuplicateSizeOptions =
        [
            new SizeOption { Label = "≥ 100 KB", Bytes = 100L * 1024 },
            new SizeOption { Label = "≥ 1 MB", Bytes = 1L * 1024 * 1024 },
            new SizeOption { Label = "≥ 10 MB", Bytes = 10L * 1024 * 1024 },
            new SizeOption { Label = "≥ 50 MB", Bytes = 50L * 1024 * 1024 }
        ];
        _selectedDupMinSize = DuplicateSizeOptions[1]; // 1 MB default

        string defaultUserDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _largeScanPath = defaultUserDir;
        _duplicateScanPath = Path.Combine(defaultUserDir, "Downloads");
        if (!Directory.Exists(_duplicateScanPath))
            _duplicateScanPath = defaultUserDir;

        foreach (var target in CleanupCatalog.CreateDefaultTargets())
        {
            target.SelectionChanged += (_, _) => RaiseJunkSummaryChanged();
            CleanupTargets.Add(target);
        }

        CleanupTargetsView = CollectionViewSource.GetDefaultView(CleanupTargets);
        CleanupTargetsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanupTarget.CategoryName)));

        DuplicateFilesView = CollectionViewSource.GetDefaultView(DuplicateFiles);
        DuplicateFilesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DuplicateFileItem.GroupLabel)));

        // Commands
        ScanJunkCommand = new AsyncRelayCommand(ScanJunkAsync, () => !IsBusy);
        CleanJunkCommand = new AsyncRelayCommand(CleanJunkAsync, () => !IsBusy && SelectedJunkFileCount > 0);
        SelectAllJunkCommand = new RelayCommand(() => SetAllJunkSelection(true), () => !IsBusy);
        DeselectAllJunkCommand = new RelayCommand(() => SetAllJunkSelection(false), () => !IsBusy);
        SelectDefaultJunkCommand = new RelayCommand(ResetDefaultJunkSelection, () => !IsBusy);

        BrowseLargeFolderCommand = new RelayCommand(() => BrowseFolder(p => LargeScanPath = p), () => !IsBusy);
        ScanLargeFilesCommand = new AsyncRelayCommand(ScanLargeFilesAsync, () => !IsBusy);
        DeleteSelectedLargeFilesCommand = new AsyncRelayCommand(DeleteSelectedLargeFilesAsync, () => !IsBusy && SelectedLargeFilesCount > 0);
        ClearLargeSelectionCommand = new RelayCommand(() =>
        {
            foreach (var f in LargeFiles) f.IsSelected = false;
            RaiseLargeSummaryChanged();
        }, () => !IsBusy && LargeFiles.Count > 0);

        BrowseDuplicateFolderCommand = new RelayCommand(() => BrowseFolder(p => DuplicateScanPath = p), () => !IsBusy);
        ScanDuplicatesCommand = new AsyncRelayCommand(ScanDuplicatesAsync, () => !IsBusy);
        AutoSelectDuplicatesCommand = new RelayCommand(AutoSelectDuplicates, () => !IsBusy && DuplicateFiles.Count > 0);
        ClearDuplicateSelectionCommand = new RelayCommand(() =>
        {
            foreach (var f in DuplicateFiles) f.IsSelected = false;
            RaiseDuplicateSummaryChanged();
        }, () => !IsBusy && DuplicateFiles.Count > 0);
        DeleteSelectedDuplicatesCommand = new AsyncRelayCommand(DeleteSelectedDuplicatesAsync, () => !IsBusy && SelectedDuplicateFilesCount > 0);

        CancelCommand = new RelayCommand(CancelCurrentOperation, () => IsBusy);
        RefreshDrivesCommand = new RelayCommand(RefreshDrives);
        RestartAsAdminCommand = new RelayCommand(RestartAsAdmin, () => !IsAdministrator && !IsBusy);
        RevealFileCommand = new RelayCommand(p =>
        {
            if (p is string path && !string.IsNullOrWhiteSpace(path))
                FormatHelper.RevealInExplorer(path);
        });
        ClearLogsCommand = new RelayCommand(() => Logs.Clear());
        CopyLogsCommand = new RelayCommand(CopyLogsToClipboard);

        RefreshDrives();
        AddLog("INFO", IsAdministrator
            ? "Khởi động PC Cleaner với quyền Administrator."
            : "Khởi động PC Cleaner ở chế độ người dùng chuẩn (Standard). Một số mục hệ thống cần quyền Admin.");
    }

    public bool IsAdministrator { get; }
    public string AdminBadgeText => IsAdministrator ? "Quyền Administrator" : "Quyền chuẩn (Standard)";

    public ObservableCollection<DriveInfoItem> Drives { get; } = [];
    public ObservableCollection<CleanupTarget> CleanupTargets { get; } = [];
    public ICollectionView CleanupTargetsView { get; }

    public ObservableCollection<LargeFileItem> LargeFiles { get; } = [];
    public ObservableCollection<DuplicateFileItem> DuplicateFiles { get; } = [];
    public ICollectionView DuplicateFilesView { get; }

    public ObservableCollection<LogEntry> Logs { get; } = [];

    public List<SizeOption> LargeSizeOptions { get; }
    public List<SizeOption> DuplicateSizeOptions { get; }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                RaiseAllCommandStates();
        }
    }

    public int ProgressPercent
    {
        get => _progressPercent;
        private set => SetProperty(ref _progressPercent, value);
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        private set => SetProperty(ref _isIndeterminate, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string SessionFreedFormatted => FormatHelper.FormatBytes(_sessionFreedBytes);

    // Junk summaries
    public long TotalScannedJunkBytes => CleanupTargets.Sum(t => t.SizeBytes);
    public long SelectedJunkBytes => CleanupTargets.Where(t => t.IsSelected).Sum(t => t.SizeBytes);
    public int SelectedJunkFileCount => CleanupTargets.Where(t => t.IsSelected).Sum(t => t.FileCount);
    public string SelectedJunkSummary =>
        $"Đã chọn: {FormatHelper.FormatBytes(SelectedJunkBytes)} ({SelectedJunkFileCount:N0} mục)";

    // Large file properties
    public string LargeScanPath
    {
        get => _largeScanPath;
        set => SetProperty(ref _largeScanPath, value);
    }

    public SizeOption SelectedLargeMinSize
    {
        get => _selectedLargeMinSize;
        set => SetProperty(ref _selectedLargeMinSize, value);
    }

    public string LargeExtensionFilter
    {
        get => _largeExtensionFilter;
        set => SetProperty(ref _largeExtensionFilter, value);
    }

    public bool SkipSystemFoldersLarge
    {
        get => _skipSystemFoldersLarge;
        set => SetProperty(ref _skipSystemFoldersLarge, value);
    }

    public bool SendToRecycleBinLarge
    {
        get => _sendToRecycleBinLarge;
        set => SetProperty(ref _sendToRecycleBinLarge, value);
    }

    public int SelectedLargeFilesCount => LargeFiles.Count(f => f.IsSelected);
    public long SelectedLargeFilesBytes => LargeFiles.Where(f => f.IsSelected).Sum(f => f.SizeBytes);
    public string LargeSelectionSummary =>
        $"Tìm thấy {LargeFiles.Count:N0} file | Đã chọn xóa: {SelectedLargeFilesCount:N0} file ({FormatHelper.FormatBytes(SelectedLargeFilesBytes)})";

    // Duplicate properties
    public string DuplicateScanPath
    {
        get => _duplicateScanPath;
        set => SetProperty(ref _duplicateScanPath, value);
    }

    public SizeOption SelectedDupMinSize
    {
        get => _selectedDupMinSize;
        set => SetProperty(ref _selectedDupMinSize, value);
    }

    public bool SkipSystemFoldersDup
    {
        get => _skipSystemFoldersDup;
        set => SetProperty(ref _skipSystemFoldersDup, value);
    }

    public bool SendToRecycleBinDup
    {
        get => _sendToRecycleBinDup;
        set => SetProperty(ref _sendToRecycleBinDup, value);
    }

    public int SelectedDuplicateFilesCount => DuplicateFiles.Count(f => f.IsSelected);
    public long SelectedDuplicateFilesBytes => DuplicateFiles.Where(f => f.IsSelected).Sum(f => f.SizeBytes);
    public string DuplicateSelectionSummary =>
        $"Tổng {DuplicateFiles.Count:N0} file trùng | Đã chọn xóa: {SelectedDuplicateFilesCount:N0} file ({FormatHelper.FormatBytes(SelectedDuplicateFilesBytes)})";

    // Commands
    public AsyncRelayCommand ScanJunkCommand { get; }
    public AsyncRelayCommand CleanJunkCommand { get; }
    public RelayCommand SelectAllJunkCommand { get; }
    public RelayCommand DeselectAllJunkCommand { get; }
    public RelayCommand SelectDefaultJunkCommand { get; }

    public RelayCommand BrowseLargeFolderCommand { get; }
    public AsyncRelayCommand ScanLargeFilesCommand { get; }
    public AsyncRelayCommand DeleteSelectedLargeFilesCommand { get; }
    public RelayCommand ClearLargeSelectionCommand { get; }

    public RelayCommand BrowseDuplicateFolderCommand { get; }
    public AsyncRelayCommand ScanDuplicatesCommand { get; }
    public RelayCommand AutoSelectDuplicatesCommand { get; }
    public RelayCommand ClearDuplicateSelectionCommand { get; }
    public AsyncRelayCommand DeleteSelectedDuplicatesCommand { get; }

    public RelayCommand CancelCommand { get; }
    public RelayCommand RefreshDrivesCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
    public RelayCommand RevealFileCommand { get; }
    public RelayCommand ClearLogsCommand { get; }
    public RelayCommand CopyLogsCommand { get; }

    private void RefreshDrives()
    {
        Drives.Clear();
        foreach (var d in _driveService.GetFixedDrives())
            Drives.Add(d);
    }

    private async Task ScanJunkAsync()
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        IsIndeterminate = false;
        ProgressPercent = 0;
        AddLog("INFO", "Bắt đầu quét rác hệ thống, Thùng rác và cache ứng dụng...");

        var progress = new Progress<ScanProgressInfo>(p =>
        {
            StatusMessage = p.CurrentItem;
            ProgressPercent = Math.Clamp(p.Percent, 0, 100);
            RaiseJunkSummaryChanged();
        });

        try
        {
            await _junkScannerService.ScanTargetsAsync(
                CleanupTargets,
                progress,
                msg => AddLog("SCAN", msg),
                _cts.Token);

            RaiseJunkSummaryChanged();
            StatusMessage = $"Quét xong! Phát hiện {FormatHelper.FormatBytes(TotalScannedJunkBytes)} dữ liệu rác ({SelectedJunkSummary}).";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã hủy quá trình quét rác.";
            AddLog("WARN", "Người dùng đã hủy quét rác.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi khi quét: {ex.Message}";
            AddLog("ERROR", $"Lỗi quét rác: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
            RaiseJunkSummaryChanged();
        }
    }

    private async Task CleanJunkAsync()
    {
        var selectedTargets = CleanupTargets
            .Where(t => t.IsSelected && (t.FileCount > 0 || t.SizeBytes > 0))
            .ToList();

        if (selectedTargets.Count == 0)
        {
            MessageBox.Show("Không có mục rác nào được chọn hoặc dữ liệu cần dọn.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        long estimatedBytes = selectedTargets.Sum(t => t.SizeBytes);
        int estimatedCount = selectedTargets.Sum(t => t.FileCount);

        var confirm = MessageBox.Show(
            $"Bạn có chắc chắn muốn dọn {selectedTargets.Count} nhóm mục đã chọn?\n\n" +
            $"• Tổng số mục: {estimatedCount:N0}\n" +
            $"• Dung lượng dự kiến giải phóng: {FormatHelper.FormatBytes(estimatedBytes)}\n\n" +
            "Lưu ý: Chỉ xóa file tạm, Thùng rác và cache ứng dụng (không xóa mật khẩu, bookmark hay dữ liệu cá nhân).",
            "Xác nhận dọn dẹp PC",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        _cts = new CancellationTokenSource();
        IsBusy = true;
        IsIndeterminate = false;
        ProgressPercent = 0;
        AddLog("INFO", $"Bắt đầu dọn {selectedTargets.Count} nhóm mục đã chọn...");

        var progress = new Progress<ScanProgressInfo>(p =>
        {
            StatusMessage = p.CurrentItem;
            ProgressPercent = Math.Clamp(p.Percent, 0, 100);
        });

        try
        {
            var result = await _junkScannerService.CleanTargetsAsync(
                selectedTargets,
                progress,
                msg => AddLog("CLEAN", msg),
                _cts.Token);

            _sessionFreedBytes += result.FreedBytes;
            OnPropertyChanged(nameof(SessionFreedFormatted));
            RefreshDrives();

            string warnText = result.Warnings.Count > 0
                ? "\n\nLưu ý:\n- " + string.Join("\n- ", result.Warnings)
                : string.Empty;

            StatusMessage = $"Hoàn tất dọn dẹp! Đã giải phóng {FormatHelper.FormatBytes(result.FreedBytes)} ({result.DeletedFiles:N0} mục).";
            MessageBox.Show(
                $"Dọn dẹp hoàn tất!\n\n" +
                $"• Dung lượng đã giải phóng: {FormatHelper.FormatBytes(result.FreedBytes)}\n" +
                $"• Số file/mục đã xóa: {result.DeletedFiles:N0}\n" +
                $"• Số file bỏ qua (đang được mở/khóa): {result.SkippedFiles:N0}" +
                warnText,
                "Hoàn tất dọn dẹp",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã dừng quá trình dọn dẹp.";
            AddLog("WARN", "Người dùng đã hủy dọn dẹp.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi khi dọn dẹp: {ex.Message}";
            AddLog("ERROR", $"Lỗi dọn dẹp: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
            RaiseJunkSummaryChanged();
        }
    }

    private async Task ScanLargeFilesAsync()
    {
        if (!Directory.Exists(LargeScanPath))
        {
            MessageBox.Show("Thư mục quét không tồn tại. Vui lòng chọn thư mục hợp lệ.", "Lỗi đường dẫn", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _cts = new CancellationTokenSource();
        IsBusy = true;
        IsIndeterminate = true;
        LargeFiles.Clear();
        RaiseLargeSummaryChanged();
        AddLog("INFO", $"Quét file lớn ({SelectedLargeMinSize.Label}) tại: {LargeScanPath}");

        var progress = new Progress<ScanProgressInfo>(p =>
        {
            StatusMessage = p.CurrentItem;
            if (p.Percent >= 0)
            {
                IsIndeterminate = false;
                ProgressPercent = Math.Clamp(p.Percent, 0, 100);
            }
        });

        try
        {
            var items = await _largeFileScannerService.ScanAsync(
                LargeScanPath,
                SelectedLargeMinSize.Bytes,
                SkipSystemFoldersLarge,
                LargeExtensionFilter,
                progress,
                _cts.Token);

            foreach (var item in items)
            {
                item.SelectionChanged += (_, _) => RaiseLargeSummaryChanged();
                LargeFiles.Add(item);
            }

            AddLog("SCAN", $"Tìm thấy {items.Count:N0} file lớn ({FormatHelper.FormatBytes(items.Sum(i => i.SizeBytes))}).");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã hủy quét file dung lượng lớn.";
            AddLog("WARN", "Người dùng đã hủy quét file lớn.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi quét file lớn: {ex.Message}";
            AddLog("ERROR", $"Lỗi quét file lớn: {ex.Message}");
        }
        finally
        {
            IsIndeterminate = false;
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
            RaiseLargeSummaryChanged();
        }
    }

    private async Task DeleteSelectedLargeFilesAsync()
    {
        var selected = LargeFiles.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0)
            return;

        long totalBytes = selected.Sum(f => f.SizeBytes);
        string modeText = SendToRecycleBinLarge
            ? "chuyển vào Thùng rác (có thể khôi phục)"
            : "XÓA VĨNH VIỄN (không thể khôi phục)";

        var confirm = MessageBox.Show(
            $"Bạn muốn {modeText} {selected.Count:N0} file đã chọn ({FormatHelper.FormatBytes(totalBytes)})?",
            SendToRecycleBinLarge ? "Xác nhận chuyển vào Thùng rác" : "Cảnh báo xóa vĩnh viễn",
            MessageBoxButton.YesNo,
            SendToRecycleBinLarge ? MessageBoxImage.Question : MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        IsBusy = true;
        IsIndeterminate = false;
        int deleted = 0;
        int failed = 0;
        long freed = 0;

        try
        {
            var removedItems = new List<LargeFileItem>();

            await Task.Run(() =>
            {
                for (int i = 0; i < selected.Count; i++)
                {
                    var item = selected[i];
                    var (ok, err) = _recycleBinService.DeleteFile(item.FilePath, SendToRecycleBinLarge);
                    if (ok)
                    {
                        deleted++;
                        freed += item.SizeBytes;
                        removedItems.Add(item);
                        AddLog("DELETE", $"Đã {(SendToRecycleBinLarge ? "chuyển Thùng rác" : "xóa")}: {item.FilePath} ({item.SizeFormatted})");
                    }
                    else
                    {
                        failed++;
                        AddLog("WARN", $"Không thể xóa {item.FilePath}: {err}");
                    }

                    int pct = (int)Math.Round((double)(i + 1) / selected.Count * 100);
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        ProgressPercent = pct;
                        StatusMessage = $"Đang xử lý ({i + 1}/{selected.Count}): {item.FileName}";
                    });
                }
            });

            foreach (var item in removedItems)
                LargeFiles.Remove(item);

            if (!SendToRecycleBinLarge)
            {
                _sessionFreedBytes += freed;
                OnPropertyChanged(nameof(SessionFreedFormatted));
            }
            RefreshDrives();

            StatusMessage = $"Đã xử lý {deleted:N0} file ({FormatHelper.FormatBytes(freed)}), lỗi/bỏ qua: {failed:N0}.";
        }
        finally
        {
            IsBusy = false;
            RaiseLargeSummaryChanged();
        }
    }

    private async Task ScanDuplicatesAsync()
    {
        if (!Directory.Exists(DuplicateScanPath))
        {
            MessageBox.Show("Thư mục quét không tồn tại. Vui lòng chọn thư mục hợp lệ.", "Lỗi đường dẫn", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _cts = new CancellationTokenSource();
        IsBusy = true;
        IsIndeterminate = true;
        DuplicateFiles.Clear();
        RaiseDuplicateSummaryChanged();
        AddLog("INFO", $"Bắt đầu quét file trùng lặp ({SelectedDupMinSize.Label}) tại: {DuplicateScanPath}");

        var progress = new Progress<ScanProgressInfo>(p =>
        {
            StatusMessage = p.CurrentItem;
            if (p.Percent >= 0)
            {
                IsIndeterminate = false;
                ProgressPercent = Math.Clamp(p.Percent, 0, 100);
            }
        });

        try
        {
            var items = await _duplicateScannerService.ScanAsync(
                DuplicateScanPath,
                SelectedDupMinSize.Bytes,
                SkipSystemFoldersDup,
                progress,
                _cts.Token);

            foreach (var item in items)
            {
                item.SelectionChanged += (_, _) => RaiseDuplicateSummaryChanged();
                DuplicateFiles.Add(item);
            }

            DuplicateFilesView.Refresh();
            int groupCount = items.Select(i => i.GroupId).Distinct().Count();
            AddLog("SCAN", $"Tìm thấy {groupCount:N0} nhóm file trùng lặp ({items.Count:N0} file).");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Đã hủy quét file trùng lặp.";
            AddLog("WARN", "Người dùng đã hủy quét file trùng lặp.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lỗi quét file trùng lặp: {ex.Message}";
            AddLog("ERROR", $"Lỗi quét trùng lặp: {ex.Message}");
        }
        finally
        {
            IsIndeterminate = false;
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
            RaiseDuplicateSummaryChanged();
        }
    }

    private void AutoSelectDuplicates()
    {
        foreach (var item in DuplicateFiles)
            item.IsSelected = !item.IsRecommendedKeep;

        RaiseDuplicateSummaryChanged();
        StatusMessage = $"Đã tự động chọn {SelectedDuplicateFilesCount:N0} bản sao ({FormatHelper.FormatBytes(SelectedDuplicateFilesBytes)}), giữ lại mỗi nhóm 1 bản gốc.";
    }

    private async Task DeleteSelectedDuplicatesAsync()
    {
        var selected = DuplicateFiles.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0)
            return;

        // Safety check: warn if user selected ALL files inside any duplicate group
        var fullySelectedGroups = DuplicateFiles
            .GroupBy(f => f.GroupId)
            .Where(g => g.All(f => f.IsSelected))
            .Select(g => g.Key)
            .ToList();

        string extraWarning = fullySelectedGroups.Count > 0
            ? $"\n\n⚠ CẢNH BÁO: Có {fullySelectedGroups.Count} nhóm bị chọn xóa TẤT CẢ các bản (không giữ lại bản gốc nào)!"
            : string.Empty;

        long totalBytes = selected.Sum(f => f.SizeBytes);
        string modeText = SendToRecycleBinDup
            ? "chuyển vào Thùng rác (an toàn)"
            : "XÓA VĨNH VIỄN (không thể khôi phục)";

        var confirm = MessageBox.Show(
            $"Bạn muốn {modeText} {selected.Count:N0} file trùng lặp đã chọn ({FormatHelper.FormatBytes(totalBytes)})?{extraWarning}",
            "Xác nhận xóa file trùng lặp",
            MessageBoxButton.YesNo,
            fullySelectedGroups.Count > 0 || !SendToRecycleBinDup ? MessageBoxImage.Warning : MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        IsBusy = true;
        IsIndeterminate = false;
        int deleted = 0;
        int failed = 0;
        long freed = 0;

        try
        {
            var removed = new List<DuplicateFileItem>();

            await Task.Run(() =>
            {
                for (int i = 0; i < selected.Count; i++)
                {
                    var item = selected[i];
                    var (ok, err) = _recycleBinService.DeleteFile(item.FilePath, SendToRecycleBinDup);
                    if (ok)
                    {
                        deleted++;
                        freed += item.SizeBytes;
                        removed.Add(item);
                        AddLog("DELETE", $"Đã {(SendToRecycleBinDup ? "chuyển Thùng rác" : "xóa")} bản sao: {item.FilePath} ({item.SizeFormatted})");
                    }
                    else
                    {
                        failed++;
                        AddLog("WARN", $"Không thể xóa {item.FilePath}: {err}");
                    }

                    int pct = (int)Math.Round((double)(i + 1) / selected.Count * 100);
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        ProgressPercent = pct;
                        StatusMessage = $"Đang xóa ({i + 1}/{selected.Count}): {item.FileName}";
                    });
                }
            });

            foreach (var item in removed)
                DuplicateFiles.Remove(item);

            // Remove groups that now only have 1 file left (no longer duplicate)
            var singletons = DuplicateFiles
                .GroupBy(f => f.GroupId)
                .Where(g => g.Count() < 2)
                .SelectMany(g => g)
                .ToList();
            foreach (var s in singletons)
                DuplicateFiles.Remove(s);

            DuplicateFilesView.Refresh();

            if (!SendToRecycleBinDup)
            {
                _sessionFreedBytes += freed;
                OnPropertyChanged(nameof(SessionFreedFormatted));
            }
            RefreshDrives();

            StatusMessage = $"Đã xử lý {deleted:N0} bản sao ({FormatHelper.FormatBytes(freed)}), lỗi/bỏ qua: {failed:N0}.";
        }
        finally
        {
            IsBusy = false;
            RaiseDuplicateSummaryChanged();
        }
    }

    private void SetAllJunkSelection(bool selected)
    {
        foreach (var target in CleanupTargets)
            target.IsSelected = selected;
        RaiseJunkSummaryChanged();
    }

    private void ResetDefaultJunkSelection()
    {
        var defaults = CleanupCatalog.CreateDefaultTargets().ToDictionary(t => t.Id, t => t.IsSelected);
        foreach (var target in CleanupTargets)
        {
            if (defaults.TryGetValue(target.Id, out bool isSel))
                target.IsSelected = isSel;
        }
        RaiseJunkSummaryChanged();
    }

    private void BrowseFolder(Action<string> setPath)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Chọn thư mục hoặc ổ đĩa để quét",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            setPath(dialog.FolderName);
    }

    private void CancelCurrentOperation()
    {
        _cts?.Cancel();
        StatusMessage = "Đang hủy thao tác...";
    }

    private void RestartAsAdmin()
    {
        if (FormatHelper.RestartAsAdministrator())
            Application.Current.Shutdown();
    }

    private void CopyLogsToClipboard()
    {
        if (Logs.Count == 0)
            return;
        string allText = string.Join(Environment.NewLine, Logs.Select(l => l.Formatted));
        Clipboard.SetText(allText);
        StatusMessage = "Đã sao chép nhật ký vào Clipboard.";
    }

    private void AddLog(string level, string message)
    {
        var entry = new LogEntry { Timestamp = DateTime.Now, Level = level, Message = message };
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Logs.Insert(0, entry);
            if (Logs.Count > 500)
                Logs.RemoveAt(Logs.Count - 1);
        }
        else
        {
            dispatcher.Invoke(() =>
            {
                Logs.Insert(0, entry);
                if (Logs.Count > 500)
                    Logs.RemoveAt(Logs.Count - 1);
            });
        }
    }

    private void RaiseJunkSummaryChanged()
    {
        OnPropertyChanged(nameof(TotalScannedJunkBytes));
        OnPropertyChanged(nameof(SelectedJunkBytes));
        OnPropertyChanged(nameof(SelectedJunkFileCount));
        OnPropertyChanged(nameof(SelectedJunkSummary));
        CleanJunkCommand.RaiseCanExecuteChanged();
    }

    private void RaiseLargeSummaryChanged()
    {
        OnPropertyChanged(nameof(SelectedLargeFilesCount));
        OnPropertyChanged(nameof(SelectedLargeFilesBytes));
        OnPropertyChanged(nameof(LargeSelectionSummary));
        DeleteSelectedLargeFilesCommand.RaiseCanExecuteChanged();
        ClearLargeSelectionCommand.RaiseCanExecuteChanged();
    }

    private void RaiseDuplicateSummaryChanged()
    {
        OnPropertyChanged(nameof(SelectedDuplicateFilesCount));
        OnPropertyChanged(nameof(SelectedDuplicateFilesBytes));
        OnPropertyChanged(nameof(DuplicateSelectionSummary));
        AutoSelectDuplicatesCommand.RaiseCanExecuteChanged();
        ClearDuplicateSelectionCommand.RaiseCanExecuteChanged();
        DeleteSelectedDuplicatesCommand.RaiseCanExecuteChanged();
    }

    private void RaiseAllCommandStates()
    {
        ScanJunkCommand.RaiseCanExecuteChanged();
        CleanJunkCommand.RaiseCanExecuteChanged();
        SelectAllJunkCommand.RaiseCanExecuteChanged();
        DeselectAllJunkCommand.RaiseCanExecuteChanged();
        SelectDefaultJunkCommand.RaiseCanExecuteChanged();

        BrowseLargeFolderCommand.RaiseCanExecuteChanged();
        ScanLargeFilesCommand.RaiseCanExecuteChanged();
        DeleteSelectedLargeFilesCommand.RaiseCanExecuteChanged();
        ClearLargeSelectionCommand.RaiseCanExecuteChanged();

        BrowseDuplicateFolderCommand.RaiseCanExecuteChanged();
        ScanDuplicatesCommand.RaiseCanExecuteChanged();
        AutoSelectDuplicatesCommand.RaiseCanExecuteChanged();
        ClearDuplicateSelectionCommand.RaiseCanExecuteChanged();
        DeleteSelectedDuplicatesCommand.RaiseCanExecuteChanged();

        CancelCommand.RaiseCanExecuteChanged();
        RestartAsAdminCommand.RaiseCanExecuteChanged();
    }
}
