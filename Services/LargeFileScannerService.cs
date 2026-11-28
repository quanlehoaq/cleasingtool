using System.IO;
using PCCleaner.Models;

namespace PCCleaner.Services;

public sealed class LargeFileScannerService
{
    public async Task<List<LargeFileItem>> ScanAsync(
        string rootPath,
        long minSizeBytes,
        bool skipSystemFolders,
        string? extensionFilter,
        IProgress<ScanProgressInfo>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var results = new List<LargeFileItem>();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                return results;

            string? normalizedExt = string.IsNullOrWhiteSpace(extensionFilter)
                ? null
                : (extensionFilter.StartsWith('.') ? extensionFilter.Trim() : "." + extensionFilter.Trim());

            var stack = new Stack<string>();
            stack.Push(rootPath);

            int scannedDirs = 0;
            long foundBytes = 0;
            var lastReport = DateTime.UtcNow;

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string currentDir = stack.Pop();
                scannedDirs++;

                if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 120)
                {
                    lastReport = DateTime.UtcNow;
                    progress?.Report(new ScanProgressInfo
                    {
                        CurrentItem = $"Đang quét ({scannedDirs:N0} thư mục): {currentDir}",
                        Percent = -1,
                        FoundBytes = foundBytes,
                        FoundCount = results.Count
                    });
                }

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(currentDir);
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

                        if (info.Length < minSizeBytes)
                            continue;

                        if (normalizedExt is not null &&
                            !info.Extension.Equals(normalizedExt, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        foundBytes += info.Length;
                        results.Add(new LargeFileItem
                        {
                            FilePath = info.FullName,
                            FileName = info.Name,
                            DirectoryPath = info.DirectoryName ?? string.Empty,
                            Extension = string.IsNullOrEmpty(info.Extension) ? "(không có)" : info.Extension.ToLowerInvariant(),
                            SizeBytes = info.Length,
                            LastModified = info.LastWriteTime
                        });
                    }
                    catch
                    {
                        // Skip inaccessible files
                    }
                }

                IEnumerable<string> subDirs;
                try
                {
                    subDirs = Directory.EnumerateDirectories(currentDir);
                }
                catch
                {
                    continue;
                }

                foreach (string subDir in subDirs)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var dirInfo = new DirectoryInfo(subDir);
                        if (FormatHelper.IsReparsePoint(dirInfo))
                            continue;

                        if (skipSystemFolders && FormatHelper.IsProtectedSystemDirectory(subDir))
                            continue;

                        stack.Push(subDir);
                    }
                    catch
                    {
                        // Skip inaccessible folders
                    }
                }
            }

            results.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));

            progress?.Report(new ScanProgressInfo
            {
                CurrentItem = $"Hoàn tất quét! Tìm thấy {results.Count:N0} file lớn ({FormatHelper.FormatBytes(foundBytes)}).",
                Percent = 100,
                FoundBytes = foundBytes,
                FoundCount = results.Count
            });

            return results;
        }, ct);
    }
}
