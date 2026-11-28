using System.IO;
using PCCleaner.Models;

namespace PCCleaner.Services;

public static class CleanupCatalog
{
    public static List<CleanupTarget> CreateDefaultTargets()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string userTemp = Path.GetTempPath();

        return
        [
            // ==================== SYSTEM JUNK ====================
            new CleanupTarget
            {
                Id = "user-temp",
                Name = "Thư mục Temp người dùng (%TEMP%)",
                Description = "File tạm do các ứng dụng và bộ cài đặt tạo ra trong quá trình chạy.",
                Category = CleanupCategory.SystemJunk,
                IsSelected = true,
                Rules = [new PathRule { PathPattern = userTemp }]
            },
            new CleanupTarget
            {
                Id = "windows-temp",
                Name = "Thư mục Windows Temp",
                Description = "File tạm của hệ điều hành tại C:\\Windows\\Temp (nên chạy quyền Admin).",
                Category = CleanupCategory.SystemJunk,
                RequiresAdmin = true,
                IsSelected = true,
                Rules = [new PathRule { PathPattern = Path.Combine(windowsDir, "Temp") }]
            },
            new CleanupTarget
            {
                Id = "crash-dumps",
                Name = "Báo cáo lỗi & Crash Dumps (WER)",
                Description = "File dump khi ứng dụng bị crash và báo cáo lỗi Windows Error Reporting.",
                Category = CleanupCategory.SystemJunk,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(localAppData, "CrashDumps") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Microsoft", "Windows", "WER", "ReportQueue") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Microsoft", "Windows", "WER", "ReportArchive") },
                    new PathRule { PathPattern = Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue") },
                    new PathRule { PathPattern = Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive") }
                ]
            },
            new CleanupTarget
            {
                Id = "thumbnail-cache",
                Name = "Cache ảnh thu nhỏ (Thumbnail Cache)",
                Description = "Ảnh xem trước của Windows Explorer (sẽ tự tạo lại khi cần).",
                Category = CleanupCategory.SystemJunk,
                IsSelected = true,
                Rules =
                [
                    new PathRule
                    {
                        PathPattern = Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"),
                        SearchPattern = "thumbcache_*.db",
                        Recursive = false
                    }
                ]
            },
            new CleanupTarget
            {
                Id = "windows-logs",
                Name = "File nhật ký hệ thống (Windows Logs)",
                Description = "Các file .log cũ trong thư mục Windows\\Logs và Temp logs.",
                Category = CleanupCategory.SystemJunk,
                RequiresAdmin = true,
                IsSelected = true,
                Rules =
                [
                    new PathRule
                    {
                        PathPattern = Path.Combine(windowsDir, "Logs"),
                        SearchPattern = "*.log",
                        Recursive = true
                    }
                ]
            },
            new CleanupTarget
            {
                Id = "windows-prefetch",
                Name = "Windows Prefetch",
                Description = "Dữ liệu tăng tốc khởi chạy app (cần quyền Admin, có thể làm lần mở app tiếp theo chậm hơn nhẹ).",
                Category = CleanupCategory.SystemJunk,
                RequiresAdmin = true,
                IsSelected = false,
                Rules =
                [
                    new PathRule
                    {
                        PathPattern = Path.Combine(windowsDir, "Prefetch"),
                        SearchPattern = "*.pf",
                        Recursive = false
                    }
                ]
            },

            // ==================== RECYCLE BIN ====================
            new CleanupTarget
            {
                Id = "recycle-bin",
                Name = "Thùng rác Windows (Recycle Bin)",
                Description = "Làm trống toàn bộ file đã xóa nằm trong Thùng rác trên tất cả các ổ đĩa.",
                Category = CleanupCategory.RecycleBin,
                IsRecycleBin = true,
                IsSelected = true
            },

            // ==================== BROWSER CACHE ====================
            new CleanupTarget
            {
                Id = "chrome-cache",
                Name = "Cache Google Chrome",
                Description = "Chỉ xóa cache web & GPUCache. Không ảnh hưởng mật khẩu, lịch sử, cookie hay bookmark.",
                Category = CleanupCategory.BrowserCache,
                IsSelected = true,
                Rules = CreateChromiumCacheRules(Path.Combine(localAppData, "Google", "Chrome", "User Data"))
            },
            new CleanupTarget
            {
                Id = "edge-cache",
                Name = "Cache Microsoft Edge",
                Description = "Chỉ xóa cache web & GPUCache. Giữ nguyên phiên đăng nhập và bookmark.",
                Category = CleanupCategory.BrowserCache,
                IsSelected = true,
                Rules = CreateChromiumCacheRules(Path.Combine(localAppData, "Microsoft", "Edge", "User Data"))
            },
            new CleanupTarget
            {
                Id = "coccoc-cache",
                Name = "Cache Cốc Cốc",
                Description = "Chỉ xóa cache web & GPUCache của trình duyệt Cốc Cốc.",
                Category = CleanupCategory.BrowserCache,
                IsSelected = true,
                Rules = CreateChromiumCacheRules(Path.Combine(localAppData, "CocCoc", "Browser", "User Data"))
            },
            new CleanupTarget
            {
                Id = "brave-cache",
                Name = "Cache Brave Browser",
                Description = "Chỉ xóa cache web & GPUCache của trình duyệt Brave.",
                Category = CleanupCategory.BrowserCache,
                IsSelected = true,
                Rules = CreateChromiumCacheRules(Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"))
            },
            new CleanupTarget
            {
                Id = "firefox-cache",
                Name = "Cache Mozilla Firefox",
                Description = "Chỉ xóa thư mục cache2 của các hồ sơ Firefox, giữ nguyên dữ liệu duyệt web.",
                Category = CleanupCategory.BrowserCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles", "*", "cache2") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles", "*", "startupCache") }
                ]
            },
            new CleanupTarget
            {
                Id = "opera-cache",
                Name = "Cache Opera / Opera GX",
                Description = "Chỉ xóa cache web & GPUCache của Opera và Opera GX.",
                Category = CleanupCategory.BrowserCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(localAppData, "Opera Software", "*", "Cache") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Opera Software", "*", "Code Cache") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Opera Software", "*", "GPUCache") }
                ]
            },

            // ==================== DEV & APP CACHE ====================
            new CleanupTarget
            {
                Id = "npm-cache",
                Name = "Cache npm / Yarn",
                Description = "Bộ nhớ đệm gói tải về của Node.js (npm-cache, Yarn Cache).",
                Category = CleanupCategory.DevAppCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(localAppData, "npm-cache") },
                    new PathRule { PathPattern = Path.Combine(appData, "npm-cache") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Yarn", "Cache") }
                ]
            },
            new CleanupTarget
            {
                Id = "pip-cache",
                Name = "Cache pip (Python)",
                Description = "Các file wheel/tar tải về tạm thời của pip tại LocalAppData\\pip\\cache.",
                Category = CleanupCategory.DevAppCache,
                IsSelected = true,
                Rules = [new PathRule { PathPattern = Path.Combine(localAppData, "pip", "cache") }]
            },
            new CleanupTarget
            {
                Id = "nuget-http-cache",
                Name = "Cache HTTP NuGet (.NET)",
                Description = "Cache metadata v3-cache và plugins-cache của NuGet (không xóa gói offline).",
                Category = CleanupCategory.DevAppCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(localAppData, "NuGet", "v3-cache") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "NuGet", "plugins-cache") }
                ]
            },
            new CleanupTarget
            {
                Id = "nuget-packages",
                Name = "Kho gói NuGet Global (.nuget\\packages)",
                Description = "Xóa toàn bộ gói NuGet đã tải (dự án .NET sẽ cần tải lại khi build, mặc định không chọn).",
                Category = CleanupCategory.DevAppCache,
                IsSelected = false,
                Rules = [new PathRule { PathPattern = Path.Combine(userProfile, ".nuget", "packages") }]
            },
            new CleanupTarget
            {
                Id = "vscode-cache",
                Name = "Cache & Logs VS Code",
                Description = "Xóa Cache, CachedData, GPUCache và logs của Visual Studio Code (giữ nguyên cài đặt & extension).",
                Category = CleanupCategory.DevAppCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(appData, "Code", "Cache") },
                    new PathRule { PathPattern = Path.Combine(appData, "Code", "CachedData") },
                    new PathRule { PathPattern = Path.Combine(appData, "Code", "GPUCache") },
                    new PathRule { PathPattern = Path.Combine(appData, "Code", "logs") }
                ]
            },
            new CleanupTarget
            {
                Id = "discord-cache",
                Name = "Cache Discord",
                Description = "Cache hình ảnh, code và GPU của ứng dụng Discord.",
                Category = CleanupCategory.DevAppCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(appData, "discord", "Cache") },
                    new PathRule { PathPattern = Path.Combine(appData, "discord", "Code Cache") },
                    new PathRule { PathPattern = Path.Combine(appData, "discord", "GPUCache") }
                ]
            },
            new CleanupTarget
            {
                Id = "spotify-steam-cache",
                Name = "Cache Spotify & Steam Web",
                Description = "Bộ nhớ đệm phát nhạc Spotify và cache trình duyệt nội bộ Steam (htmlcache).",
                Category = CleanupCategory.DevAppCache,
                IsSelected = true,
                Rules =
                [
                    new PathRule { PathPattern = Path.Combine(localAppData, "Spotify", "Storage") },
                    new PathRule { PathPattern = Path.Combine(localAppData, "Steam", "htmlcache") }
                ]
            }
        ];
    }

    private static List<PathRule> CreateChromiumCacheRules(string userDataRoot) =>
    [
        new PathRule { PathPattern = Path.Combine(userDataRoot, "*", "Cache", "Cache_Data") },
        new PathRule { PathPattern = Path.Combine(userDataRoot, "*", "Code Cache") },
        new PathRule { PathPattern = Path.Combine(userDataRoot, "*", "GPUCache") },
        new PathRule { PathPattern = Path.Combine(userDataRoot, "*", "Service Worker", "CacheStorage") }
    ];
}
