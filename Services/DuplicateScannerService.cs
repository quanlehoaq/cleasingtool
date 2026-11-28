using System.IO;
using System.Security.Cryptography;
using PCCleaner.Models;

namespace PCCleaner.Services;

public sealed class DuplicateScannerService
{
    private const int PartialChunkSize = 64 * 1024; // 64 KB head + 64 KB tail

    public async Task<List<DuplicateFileItem>> ScanAsync(
        string rootPath,
        long minSizeBytes,
        bool skipSystemFolders,
        IProgress<ScanProgressInfo>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var results = new List<DuplicateFileItem>();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                return results;

            long effectiveMinSize = Math.Max(1, minSizeBytes);

            // Stage 1: Group files by exact byte size
            var sizeGroups = new Dictionary<long, List<FileInfo>>();
            var stack = new Stack<string>();
            stack.Push(rootPath);

            int scannedFiles = 0;
            var lastReport = DateTime.UtcNow;

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string currentDir = stack.Pop();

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

                        scannedFiles++;
                        if (info.Length < effectiveMinSize)
                            continue;

                        if (!sizeGroups.TryGetValue(info.Length, out var list))
                        {
                            list = [];
                            sizeGroups[info.Length] = list;
                        }
                        list.Add(info);
                    }
                    catch
                    {
                        // Skip inaccessible files
                    }
                }

                if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 120)
                {
                    lastReport = DateTime.UtcNow;
                    progress?.Report(new ScanProgressInfo
                    {
                        CurrentItem = $"Bước 1/3 - Gom nhóm theo kích thước ({scannedFiles:N0} file): {currentDir}",
                        Percent = -1,
                        FoundCount = scannedFiles
                    });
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
                        // Skip inaccessible directories
                    }
                }
            }

            var candidateSizeGroups = sizeGroups.Values.Where(g => g.Count >= 2).ToList();
            int totalCandidates = candidateSizeGroups.Sum(g => g.Count);
            if (totalCandidates == 0)
            {
                progress?.Report(new ScanProgressInfo
                {
                    CurrentItem = "Hoàn tất! Không tìm thấy file trùng lặp.",
                    Percent = 100
                });
                return results;
            }

            // Stage 2: Partial hash (head 64KB + tail 64KB + size)
            var partialHashGroups = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
            int processed = 0;

            foreach (var group in candidateSizeGroups)
            {
                foreach (var file in group)
                {
                    ct.ThrowIfCancellationRequested();
                    processed++;

                    if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 100)
                    {
                        lastReport = DateTime.UtcNow;
                        int pct = 20 + (int)Math.Round((double)processed / totalCandidates * 35);
                        progress?.Report(new ScanProgressInfo
                        {
                            CurrentItem = $"Bước 2/3 - So sánh nhanh ({processed:N0}/{totalCandidates:N0}): {file.Name}",
                            Percent = pct
                        });
                    }

                    string? partialHash = ComputePartialHash(file.FullName, file.Length);
                    if (partialHash is null)
                        continue;

                    if (!partialHashGroups.TryGetValue(partialHash, out var pList))
                    {
                        pList = [];
                        partialHashGroups[partialHash] = pList;
                    }
                    pList.Add(file);
                }
            }

            var partialCandidates = partialHashGroups.Values.Where(g => g.Count >= 2).ToList();
            int totalFullHashCandidates = partialCandidates.Sum(g => g.Count);

            // Stage 3: Full SHA-256 hash verification (zero false positives)
            var fullHashGroups = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
            processed = 0;

            foreach (var group in partialCandidates)
            {
                foreach (var file in group)
                {
                    ct.ThrowIfCancellationRequested();
                    processed++;

                    if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 100)
                    {
                        lastReport = DateTime.UtcNow;
                        int pct = 55 + (int)Math.Round((double)processed / Math.Max(1, totalFullHashCandidates) * 44);
                        progress?.Report(new ScanProgressInfo
                        {
                            CurrentItem = $"Bước 3/3 - Xác thực SHA-256 ({processed:N0}/{totalFullHashCandidates:N0}): {file.Name}",
                            Percent = pct
                        });
                    }

                    string? fullHash = ComputeFullSha256(file.FullName, ct);
                    if (fullHash is null)
                        continue;

                    if (!fullHashGroups.TryGetValue(fullHash, out var fList))
                    {
                        fList = [];
                        fullHashGroups[fullHash] = fList;
                    }
                    fList.Add(file);
                }
            }

            // Build sorted duplicate groups (largest wasted space first)
            var verifiedGroups = fullHashGroups
                .Where(kv => kv.Value.Count >= 2)
                .OrderByDescending(kv => kv.Value[0].Length * (kv.Value.Count - 1))
                .ToList();

            int groupId = 1;
            long wastedBytes = 0;

            foreach (var kv in verifiedGroups)
            {
                // Recommend keeping the oldest file (tie-breaker: shortest path)
                var ordered = kv.Value
                    .OrderBy(f => f.LastWriteTimeUtc)
                    .ThenBy(f => f.FullName.Length)
                    .ToList();

                wastedBytes += ordered[0].Length * (ordered.Count - 1);

                for (int i = 0; i < ordered.Count; i++)
                {
                    var file = ordered[i];
                    results.Add(new DuplicateFileItem
                    {
                        GroupId = groupId,
                        Hash = kv.Key,
                        FilePath = file.FullName,
                        FileName = file.Name,
                        DirectoryPath = file.DirectoryName ?? string.Empty,
                        SizeBytes = file.Length,
                        LastModified = file.LastWriteTime,
                        IsRecommendedKeep = i == 0,
                        IsSelected = false
                    });
                }

                groupId++;
            }

            progress?.Report(new ScanProgressInfo
            {
                CurrentItem = verifiedGroups.Count > 0
                    ? $"Tìm thấy {verifiedGroups.Count:N0} nhóm trùng lặp (có thể tiết kiệm {FormatHelper.FormatBytes(wastedBytes)})."
                    : "Hoàn tất! Không tìm thấy file trùng lặp.",
                Percent = 100,
                FoundBytes = wastedBytes,
                FoundCount = results.Count
            });

            return results;
        }, ct);
    }

    private static string? ComputePartialHash(string filePath, long fileLength)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            byte[] lenBytes = BitConverter.GetBytes(fileLength);
            hasher.AppendData(lenBytes);

            byte[] buffer = new byte[PartialChunkSize];
            int readHead = stream.Read(buffer, 0, buffer.Length);
            if (readHead > 0)
                hasher.AppendData(buffer, 0, readHead);

            if (fileLength > PartialChunkSize)
            {
                long tailPos = Math.Max(0, fileLength - PartialChunkSize);
                stream.Seek(tailPos, SeekOrigin.Begin);
                int readTail = stream.Read(buffer, 0, buffer.Length);
                if (readTail > 0)
                    hasher.AppendData(buffer, 0, readTail);
            }

            return Convert.ToHexString(hasher.GetHashAndReset());
        }
        catch
        {
            return null;
        }
    }

    private static string? ComputeFullSha256(string filePath, CancellationToken ct)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 128 * 1024);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[128 * 1024];

            int bytesRead;
            while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hasher.AppendData(buffer, 0, bytesRead);
            }

            return Convert.ToHexString(hasher.GetHashAndReset());
        }
        catch
        {
            return null;
        }
    }
}
