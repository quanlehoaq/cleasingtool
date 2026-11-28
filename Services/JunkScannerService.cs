using System.Diagnostics;
using System.IO;
using PCCleaner.Models;

namespace PCCleaner.Services;

public sealed class JunkScannerService
{
    private readonly RecycleBinService _recycleBinService;

    public JunkScannerService(RecycleBinService recycleBinService)
    {
        _recycleBinService = recycleBinService;
    }

    public async Task ScanTargetsAsync(
        IReadOnlyList<CleanupTarget> targets,
        IProgress<ScanProgressInfo>? progress,
        Action<string>? log,
        CancellationToken ct)
    {
        await Task.Run(() =>
        {
            long totalBytes = 0;
            int totalFiles = 0;
            int totalCount = Math.Max(1, targets.Count);

            for (int i = 0; i < targets.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var target = targets[i];
                target.ResetScan();

                int percent = (int)Math.Round((double)i / totalCount * 100);
                progress?.Report(new ScanProgressInfo
                {
                    CurrentItem = $"Đang quét: {target.Name}",
                    Percent = percent,
                    FoundBytes = totalBytes,
                    FoundCount = totalFiles
                });

                if (target.IsRecycleBin)
                {
                    var (rbSize, rbCount) = _recycleBinService.QueryRecycleBin();
                    target.SizeBytes = rbSize;
                    target.FileCount = rbCount;
                    target.IsScanned = true;
                    target.Status = rbCount > 0
                        ? $"Sẵn sàng dọn ({FormatHelper.FormatBytes(rbSize)})"
                        : "Đã sạch";
                    totalBytes += rbSize;
                    totalFiles += rbCount;
                    log?.Invoke($"Quét {target.Name}: {rbCount:N0} mục ({FormatHelper.FormatBytes(rbSize)})");
                    continue;
                }

                long targetBytes = 0;
                int targetFiles = 0;

                foreach (var rule in target.Rules)
                {
                    ct.ThrowIfCancellationRequested();
                    foreach (string resolvedDir in ExpandWildcardDirectories(rule.PathPattern))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!Directory.Exists(resolvedDir) || FormatHelper.IsUnsafeToBulkDeleteDirectory(resolvedDir))
                            continue;

                        EnumerateRuleDirectory(
                            resolvedDir,
                            rule.SearchPattern,
                            rule.Recursive,
                            target.ScannedFiles,
                            target.ScannedDirectories,
                            ref targetBytes,
                            ref targetFiles,
                            ct);
                    }
                }

                target.SizeBytes = targetBytes;
                target.FileCount = targetFiles;
                target.IsScanned = true;
                target.Status = targetFiles > 0
                    ? $"Tìm thấy {targetFiles:N0} file"
                    : (target.RequiresAdmin && !FormatHelper.IsAdministrator() ? "Trống hoặc cần Admin" : "Đã sạch");

                totalBytes += targetBytes;
                totalFiles += targetFiles;
                log?.Invoke($"Quét {target.Name}: {targetFiles:N0} file ({FormatHelper.FormatBytes(targetBytes)})");
            }

            progress?.Report(new ScanProgressInfo
            {
                CurrentItem = "Hoàn tất quét rác hệ thống.",
                Percent = 100,
                FoundBytes = totalBytes,
                FoundCount = totalFiles
            });
        }, ct);
    }

    public async Task<CleanResult> CleanTargetsAsync(
        IReadOnlyList<CleanupTarget> selectedTargets,
        IProgress<ScanProgressInfo>? progress,
        Action<string>? log,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var result = new CleanResult();

            // Warn if browsers are currently running and browser cache is selected
            if (selectedTargets.Any(t => t.Category == CleanupCategory.BrowserCache && t.FileCount > 0))
            {
                var runningBrowsers = GetRunningBrowserNames();
                if (runningBrowsers.Count > 0)
                {
                    string warn = $"Trình duyệt đang mở ({string.Join(", ", runningBrowsers)}): một số file cache đang khóa sẽ được bỏ qua an toàn.";
                    result.Warnings.Add(warn);
                    log?.Invoke($"CẢNH BÁO: {warn}");
                }
            }

            int totalTargets = Math.Max(1, selectedTargets.Count);

            for (int i = 0; i < selectedTargets.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var target = selectedTargets[i];

                progress?.Report(new ScanProgressInfo
                {
                    CurrentItem = $"Đang dọn: {target.Name}",
                    Percent = (int)Math.Round((double)i / totalTargets * 100),
                    FoundBytes = result.FreedBytes,
                    FoundCount = result.DeletedFiles
                });

                if (target.IsRecycleBin)
                {
                    long beforeBytes = target.SizeBytes;
                    int beforeCount = target.FileCount;
                    if (beforeCount > 0 || beforeBytes > 0)
                    {
                        var (ok, err) = _recycleBinService.EmptyRecycleBin();
                        if (ok)
                        {
                            result.FreedBytes += beforeBytes;
                            result.DeletedFiles += beforeCount;
                            target.SizeBytes = 0;
                            target.FileCount = 0;
                            target.Status = "Đã dọn sạch";
                            log?.Invoke($"Đã dọn {target.Name}: giải phóng {FormatHelper.FormatBytes(beforeBytes)} ({beforeCount:N0} mục).");
                        }
                        else
                        {
                            target.Status = "Lỗi dọn Thùng rác";
                            if (!string.IsNullOrEmpty(err))
                            {
                                result.Warnings.Add(err);
                                log?.Invoke($"LỖI: {err}");
                            }
                        }
                    }
                    else
                    {
                        target.Status = "Đã sạch";
                    }
                    continue;
                }

                long targetFreed = 0;
                int targetDeleted = 0;
                int targetSkipped = 0;

                foreach (string filePath in target.ScannedFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (!File.Exists(filePath))
                            continue;

                        var info = new FileInfo(filePath);
                        if (FormatHelper.IsReparsePoint(info))
                        {
                            targetSkipped++;
                            continue;
                        }

                        long len = info.Length;
                        if ((info.Attributes & FileAttributes.ReadOnly) != 0)
                            info.Attributes &= ~FileAttributes.ReadOnly;

                        info.Delete();
                        targetFreed += len;
                        targetDeleted++;
                    }
                    catch
                    {
                        // Locked or access denied: skip safely
                        targetSkipped++;
                    }
                }

                // Clean empty subdirectories bottom-up (only subdirectories inside scanned cache/temp roots)
                for (int d = target.ScannedDirectories.Count - 1; d >= 0; d--)
                {
                    ct.ThrowIfCancellationRequested();
                    string dirPath = target.ScannedDirectories[d];
                    try
                    {
                        if (Directory.Exists(dirPath) &&
                            !FormatHelper.IsUnsafeToBulkDeleteDirectory(dirPath) &&
                            !Directory.EnumerateFileSystemEntries(dirPath).Any())
                        {
                            Directory.Delete(dirPath, false);
                            result.DeletedDirectories++;
                        }
                    }
                    catch
                    {
                        // Ignore locked directories
                    }
                }

                result.FreedBytes += targetFreed;
                result.DeletedFiles += targetDeleted;
                result.SkippedFiles += targetSkipped;

                target.ScannedFiles.Clear();
                target.ScannedDirectories.Clear();
                target.SizeBytes = Math.Max(0, target.SizeBytes - targetFreed);
                target.FileCount = targetSkipped;
                target.Status = targetSkipped > 0
                    ? $"Đã xóa {targetDeleted:N0}, bỏ qua {targetSkipped:N0} file đang dùng"
                    : (targetDeleted > 0 ? $"Đã dọn ({FormatHelper.FormatBytes(targetFreed)})" : "Đã sạch");

                log?.Invoke($"Dọn {target.Name}: xóa {targetDeleted:N0} file ({FormatHelper.FormatBytes(targetFreed)}), bỏ qua {targetSkipped:N0} file đang khóa.");
            }

            progress?.Report(new ScanProgressInfo
            {
                CurrentItem = $"Hoàn tất! Đã giải phóng {FormatHelper.FormatBytes(result.FreedBytes)}.",
                Percent = 100,
                FoundBytes = result.FreedBytes,
                FoundCount = result.DeletedFiles
            });

            return result;
        }, ct);
    }

    public static List<string> ExpandWildcardDirectories(string pattern)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(pattern))
            return results;

        if (!pattern.Contains('*') && !pattern.Contains('?'))
        {
            if (Directory.Exists(pattern))
                results.Add(pattern);
            return results;
        }

        string? root = Path.GetPathRoot(pattern);
        if (string.IsNullOrEmpty(root))
            return results;

        string relative = pattern[root.Length..];
        string[] segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

        var currentPaths = new List<string> { root };
        foreach (string segment in segments)
        {
            var nextPaths = new List<string>();
            bool hasWildcard = segment.Contains('*') || segment.Contains('?');

            foreach (string basePath in currentPaths)
            {
                try
                {
                    if (!Directory.Exists(basePath))
                        continue;

                    if (hasWildcard)
                    {
                        foreach (string match in Directory.EnumerateDirectories(basePath, segment))
                        {
                            var dirInfo = new DirectoryInfo(match);
                            if (!FormatHelper.IsReparsePoint(dirInfo))
                                nextPaths.Add(match);
                        }
                    }
                    else
                    {
                        string combined = Path.Combine(basePath, segment);
                        if (Directory.Exists(combined))
                        {
                            var dirInfo = new DirectoryInfo(combined);
                            if (!FormatHelper.IsReparsePoint(dirInfo))
                                nextPaths.Add(combined);
                        }
                    }
                }
                catch
                {
                    // Skip inaccessible folders
                }
            }

            currentPaths = nextPaths;
            if (currentPaths.Count == 0)
                break;
        }

        results.AddRange(currentPaths);
        return results;
    }

    private static void EnumerateRuleDirectory(
        string rootDir,
        string searchPattern,
        bool recursive,
        List<string> matchedFiles,
        List<string> subDirectories,
        ref long totalBytes,
        ref int totalFiles,
        CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string current = stack.Pop();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current, searchPattern);
            }
            catch
            {
                continue;
            }

            foreach (string file in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(file);
                    if (FormatHelper.IsReparsePoint(info))
                        continue;

                    matchedFiles.Add(file);
                    totalBytes += info.Length;
                    totalFiles++;
                }
                catch
                {
                    // Skip unreadable file metadata
                }
            }

            if (!recursive)
                continue;

            IEnumerable<string> dirs;
            try
            {
                dirs = Directory.EnumerateDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (string dir in dirs)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    if (FormatHelper.IsReparsePoint(dirInfo))
                        continue;

                    subDirectories.Add(dir);
                    stack.Push(dir);
                }
                catch
                {
                    // Skip unreadable directory metadata
                }
            }
        }
    }

    private static List<string> GetRunningBrowserNames()
    {
        var map = new (string ProcessName, string Label)[]
        {
            ("chrome", "Chrome"),
            ("msedge", "Edge"),
            ("firefox", "Firefox"),
            ("brave", "Brave"),
            ("browser", "Cốc Cốc"),
            ("opera", "Opera")
        };

        var running = new List<string>();
        foreach (var (procName, label) in map)
        {
            try
            {
                var procs = Process.GetProcessesByName(procName);
                if (procs.Length > 0)
                    running.Add(label);
                foreach (var p in procs)
                    p.Dispose();
            }
            catch
            {
                // Ignore
            }
        }

        return running;
    }
}
