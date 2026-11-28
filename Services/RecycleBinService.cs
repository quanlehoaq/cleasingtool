using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace PCCleaner.Services;

public sealed class RecycleBinService
{
    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    public (long SizeBytes, int ItemCount) QueryRecycleBin()
    {
        var info = new SHQUERYRBINFO
        {
            cbSize = Marshal.SizeOf<SHQUERYRBINFO>()
        };

        int hr = SHQueryRecycleBinW(null, ref info);
        if (hr != 0)
            return (0, 0);

        int count = info.i64NumItems > int.MaxValue ? int.MaxValue : (int)Math.Max(0, info.i64NumItems);
        return (Math.Max(0, info.i64Size), count);
    }

    public (bool Success, string? ErrorMessage) EmptyRecycleBin()
    {
        int hr = SHEmptyRecycleBinW(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        // S_OK (0) or E_UNEXPECTED (-2147418113 when already empty on some Windows builds)
        if (hr == 0 || hr == unchecked((int)0x8000FFFF))
            return (true, null);

        return (false, $"Không thể dọn Thùng rác (mã lỗi 0x{hr:X8}).");
    }

    public (bool Success, string? ErrorMessage) DeleteFile(string filePath, bool sendToRecycleBin)
    {
        try
        {
            if (!File.Exists(filePath))
                return (true, null);

            if (sendToRecycleBin)
            {
                FileSystem.DeleteFile(filePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            else
            {
                var attrs = File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
                File.Delete(filePath);
            }

            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
