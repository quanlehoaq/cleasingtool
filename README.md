# PC Cleaner (WPF / .NET 10)

Ứng dụng quét dọn rác và tối ưu dung lượng cho Windows viết bằng C# / WPF.

## Tính năng chính
1. **Dọn dẹp hệ thống (Quét trước — Xem dung lượng — Xác nhận mới xóa)**
   - **File rác hệ thống**: `%TEMP%`, `C:\Windows\Temp`, Crash Dumps / WER, Thumbnail Cache, Windows Logs, Windows Prefetch (tùy chọn).
   - **Thùng rác Windows**: Kiểm tra dung lượng thực và làm trống qua Win32 Shell API.
   - **Cache trình duyệt**: Chrome, Microsoft Edge, Cốc Cốc, Brave, Firefox, Opera / Opera GX *(chỉ xóa cache, không xóa mật khẩu, lịch sử, cookie hay bookmark)*.
   - **Cache lập trình & ứng dụng**: npm/Yarn, pip, NuGet HTTP Cache, VS Code Cache & Logs, Discord, Spotify, Steam Web Cache.
2. **Tìm file dung lượng lớn**
   - Chọn bất kỳ thư mục hoặc ổ đĩa, lọc theo ngưỡng (50 MB → 1 GB) và đuôi file (`.mp4`, `.iso`, `.zip`...).
   - Tự động bỏ qua thư mục hệ thống nhạy cảm, cho phép mở trực tiếp trong Windows Explorer, mặc định chuyển vào Thùng rác an toàn.
3. **Tìm file trùng lặp (Xác thực SHA-256 3 tầng)**
   - So sánh theo **Kích thước → Hash nhanh đầu/cuối → SHA-256 toàn bộ file** đảm bảo không nhận nhầm.
   - Có nút **Chọn bản sao thông minh** (tự động giữ lại 1 bản gốc cũ nhất trong mỗi nhóm).
4. **Nhật ký hoạt động** & hỗ trợ khởi chạy lại với quyền **Administrator** khi cần dọn thư mục hệ thống.

## Cách chạy nhanh
- Chạy trực tiếp file `.exe` đã xuất tại: `publish\PCCleaner.exe`
- Hoặc chạy từ mã nguồn:
  ```powershell
  dotnet run
  ```

## Cách tự đóng gói lại file `.exe` đơn lẻ
```powershell
dotnet publish -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o .\publish
```
*(Nếu muốn mang sang máy chưa cài .NET 10 Desktop Runtime, đổi `--self-contained false` thành `--self-contained true`.)*
