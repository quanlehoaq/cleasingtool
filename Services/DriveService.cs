using System.IO;
using PCCleaner.Models;

namespace PCCleaner.Services;

public sealed class DriveService
{
    public List<DriveInfoItem> GetFixedDrives()
    {
        var result = new List<DriveInfoItem>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                    continue;

                result.Add(new DriveInfoItem
                {
                    Name = drive.Name,
                    VolumeLabel = drive.VolumeLabel,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace
                });
            }
            catch
            {
                // Skip inaccessible drives
            }
        }

        return result;
    }
}
