# Hướng dẫn Build & Đóng gói tệp `.exe` tối ưu cho NetworkTools

Tài liệu này hướng dẫn cách biên dịch và xuất tệp thực thi `NetworkTools.exe` (WPF trên `.NET 10` — `net10.0-windows`) theo cấu hình Release tối ưu hiệu năng, dung lượng và tính ổn định.

---

## 1. Yêu cầu môi trường

- **Hệ điều hành**: Windows 10 / Windows 11 (x64 hoặc ARM64).
- **.NET SDK**: Phiên bản hỗ trợ `net10.0-windows` (kiểm tra bằng lệnh `dotnet --version`).
- **Trạng thái ứng dụng**: Đóng mọi cửa sổ `NetworkTools.exe` đang chạy trước khi build/publish để tránh lỗi khóa tệp (`MSB3027`).

---

## 2. Kiểm tra trước khi đóng gói

Chạy toàn bộ unit test để đảm bảo mã nguồn ổn định trước khi xuất bản:

```powershell
dotnet test NetworkTools.Tests\NetworkTools.Tests.csproj
```

---

## 3. Các phương án xuất tệp `.exe` tối ưu

### Phương án A: 1 tệp `.exe` độc lập hoàn toàn (Khuyến nghị phân phối)

Phù hợp khi gửi cho máy người dùng **chưa cài sẵn .NET 10 Desktop Runtime**. Toàn bộ runtime, thư viện native của WPF và ứng dụng được gộp vào **một tệp `.exe` duy nhất**, có biên dịch trước (`ReadyToRun`) giúp mở ứng dụng nhanh và loại bỏ tệp debug `.pdb`.

```powershell
dotnet publish NetworkTools\NetworkTools.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:PublishReadyToRun=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o publish\win-x64-standalone
```

- **Đầu ra**: `publish\win-x64-standalone\NetworkTools.exe`
- **Ưu điểm**: Copy 1 tệp duy nhất là chạy ngay trên mọi máy Windows 64-bit, khởi động nhanh nhờ `PublishReadyToRun=true`, sạch sẽ không kèm `.pdb`.
- **Nhược điểm**: Dung lượng tệp lớn hơn (khoảng ~130–160 MB do nhúng cả .NET WPF Runtime).

---

### Phương án B: 1 tệp `.exe` gọn nhẹ (Yêu cầu máy đích có .NET 10 Desktop Runtime)

Phù hợp cho môi trường nội bộ/doanh nghiệp đã cài sẵn **.NET 10 Desktop Runtime (x64)**. Tệp `.exe` cực nhẹ nhưng vẫn giữ tốc độ khởi động tốt.

```powershell
dotnet publish NetworkTools\NetworkTools.csproj `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -p:PublishReadyToRun=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o publish\win-x64-light
```

- **Đầu ra**: `publish\win-x64-light\NetworkTools.exe`
- **Ưu điểm**: Dung lượng rất nhỏ (chỉ vài MB), build nhanh.
- **Nhược điểm**: Máy chạy phải cài sẵn `.NET 10 Desktop Runtime` (x64).

---

## 4. Giải thích các cờ tối ưu đã dùng

| Tham số | Tác dụng |
|---|---|
| `-c Release` | Bật tối ưu hóa trình biên dịch C# và loại bỏ code debug. |
| `-r win-x64` | Nhắm đích Windows 64-bit (có thể đổi thành `win-x86` hoặc `win-arm64` nếu cần). |
| `-p:PublishSingleFile=true` | Đóng gói tất cả DLL managed vào một tệp `.exe` duy nhất. |
| `-p:IncludeNativeLibrariesForSelfExtract=true` | Nhúng luôn các DLL native của WPF/Windows vào bên trong `.exe` (dùng cùng `--self-contained true`). |
| `-p:PublishReadyToRun=true` | Biên dịch AOT một phần (R2R) để giảm thời gian JIT khi khởi động app. |
| `-p:DebugType=none -p:DebugSymbols=false` | Không xuất tệp `.pdb` để giảm dung lượng và gọn thư mục phát hành. |

> [!WARNING]
> **Không bật `-p:PublishTrimmed=true` cho WPF**: Ứng dụng WPF (`UseWPF=true`) sử dụng nhiều reflection và nạp BAML/XAML động; việc bật trimming có thể làm mất kiểu dữ liệu khi chạy và gây crash.

---

## 5. Tùy chọn thêm thông tin phiên bản & icon (trong `NetworkTools.csproj`)

Nếu muốn tệp `.exe` hiển thị đầy đủ thông tin bản quyền, phiên bản và icon trong Windows Properties, có thể bổ sung vào `<PropertyGroup>` của [NetworkTools.csproj](file:///d:/dev/NetworkTools/NetworkTools/NetworkTools.csproj):

```xml
<PropertyGroup>
  <AssemblyTitle>NetworkTools</AssemblyTitle>
  <Product>NetworkTools | IPv4 Workbench</Product>
  <Version>1.0.0</Version>
  <FileVersion>1.0.0.0</FileVersion>
  <!-- <ApplicationIcon>Assets\app.ico</ApplicationIcon> -->
</PropertyGroup>
```

---

## 6. Kiểm tra sau khi xuất bản & Xử lý lỗi thường gặp

1. **Chạy thử tệp `.exe` vừa tạo**:
   - Chạy trực tiếp `publish\win-x64-standalone\NetworkTools.exe` (hoặc `publish\win-x64-light\NetworkTools.exe`).
   - Kiểm tra các chức năng chính: quét CIDR, Popup menu `Chức năng ▾`, Subnet Calculator, TCP Port Tester, lưu cấu hình tại `%LOCALAPPDATA%\NetworkTools`.
2. **Lỗi `MSB3027` / `MSB3021` (File is locked)**:
   - Xảy ra khi `NetworkTools.exe` đang chạy nền. Hãy đóng ứng dụng hoặc chạy `Stop-Process -Name NetworkTools -Force` trong PowerShell trước khi build lại.
3. **Dọn dẹp thư mục build cũ nếu cần**:
   ```powershell
   dotnet clean NetworkTools\NetworkTools.csproj -c Release
   ```
