using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace PCCleaner.Services;

public static class FormatHelper
{
    private static readonly string[] SizeUnits = ["B", "KB", "MB", "GB", "TB"];

    private static readonly string[] ProtectedSystemPrefixes =
    [
        NormalizePrefix(Environment.GetFolderPath(Environment.SpecialFolder.Windows)),
        NormalizePrefix(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
        NormalizePrefix(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
        NormalizePrefix(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))
    ];

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "0 B";

        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < SizeUnits.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{value:0} {SizeUnits[unitIndex]}"
            : $"{value:0.##} {SizeUnits[unitIndex]}";
    }

    public static bool IsAdministrator()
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

    public static bool RestartAsAdministrator()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return false;

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void RevealInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Ignore explorer launch errors
        }
    }

    public static bool IsReparsePoint(FileSystemInfo info)
    {
        try
        {
            return (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
    }

    public static bool IsProtectedSystemDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
            return true;

        string dirName = Path.GetFileName(directoryPath.TrimEnd('\\', '/'));
        if (dirName.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
            dirName.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
            dirName.Equals("Recovery", StringComparison.OrdinalIgnoreCase) ||
            dirName.Equals("WinSxS", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string normalized = NormalizePrefix(directoryPath);
        foreach (string prefix in ProtectedSystemPrefixes)
        {
            if (string.IsNullOrEmpty(prefix))
                continue;

            if (normalized.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsUnsafeToBulkDeleteDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        string fullPath = Path.GetFullPath(path).TrimEnd('\\', '/');
        string root = (Path.GetPathRoot(fullPath) ?? string.Empty).TrimEnd('\\', '/');
        if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
            return true;

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\', '/');
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\', '/');
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\', '/');

        return fullPath.Equals(userProfile, StringComparison.OrdinalIgnoreCase) ||
               fullPath.Equals(windows, StringComparison.OrdinalIgnoreCase) ||
               fullPath.Equals(programFiles, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePrefix(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        return path.TrimEnd('\\', '/') + "\\";
    }
}
