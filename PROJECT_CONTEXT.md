# PROJECT_CONTEXT: NetworkTools

**Cập nhật gần nhất:** 2026-10-26 — bổ sung Device Inventory, hai chế độ hiển thị Danh sách scan / Thông tin thiết bị, lưu danh mục JSON cục bộ và thẻ thiết bị theo thứ bậc thông tin; build/runtime của gói cập nhật vẫn chờ kiểm thử trên Windows.  
**Trạng thái hiện tại:** Phiên bản cũ đã được người dùng xác nhận chạy được. Source cập nhật được bàn giao gồm subnet calculator, Network Scanner, LAN Device Discovery Pro, CSV, Settings, TCP Port Tester, Liquid Glass context menu và Device Inventory. Đã kiểm tra tĩnh ở cấp source/gói; chưa có xác nhận build/runtime Windows cho toàn bộ gói mới và chưa xác nhận push bản cập nhật này lên GitHub.

## 1. Tổng quan dự án

- **Tên dự án:** NetworkTools
- **Công nghệ:** .NET, C#, WPF, XAML.
- **Mục tiêu:** Bộ công cụ desktop hỗ trợ kỹ sư hạ tầng/SysAdmin xử lý tác vụ mạng thực tế: tính toán IPv4 subnet, quét host ICMP và kiểm tra TCP port trên máy in/server/dịch vụ ứng dụng.
- **Nguyên tắc phát triển:** Source hiện tại là nguồn sự thật. Trước khi sửa phải đọc file liên quan, giữ nguyên kiến trúc và hành vi đang hoạt động; không viết lại project hoặc thay đổi UI ngoài phạm vi yêu cầu.
- **Phân tách trách nhiệm:** XAML mô tả giao diện; `Views/MainWindow.xaml.cs` điều phối UI; `Services` chứa logic xử lý; `Models` chứa dữ liệu trao đổi giữa các thành phần.

## 2. Cấu trúc và thành phần đã biết

```text
NetworkTools/
├── NetworkTools.csproj
├── App.xaml                         # ShutdownMode=OnMainWindowClose; startup trong App.xaml.cs
├── App.xaml.cs
├── Views/                           # Cửa sổ và giao diện WPF
│   ├── MainWindow.xaml
│   ├── MainWindow.xaml.cs
│   ├── SettingsWindow.xaml
│   ├── SettingsWindow.xaml.cs
│   ├── TcpPortTesterWindow.xaml
│   ├── TcpPortTesterWindow.xaml.cs
│   ├── DeviceInventoryWindow.xaml
│   └── DeviceInventoryWindow.xaml.cs
├── Models/                          # Model dữ liệu
│   ├── AppSettings.cs
│   ├── SubnetInfo.cs
│   ├── HostScanResult.cs
│   ├── DeviceDiscoveryResult.cs
│   ├── DeviceDiscoveryProgressInfo.cs
│   ├── ScanProgressInfo.cs
│   ├── TcpPortTestResult.cs
│   └── InventoryDevice.cs
├── Services/                        # Logic kỹ thuật/nghiệp vụ
│   ├── AppSettingsService.cs
│   ├── NetworkCalculator.cs
│   ├── NetworkScanner.cs
│   ├── DeviceDiscoveryService.cs
│   ├── OuiVendorLookupService.cs
│   ├── CsvExportService.cs
│   ├── TcpPortTesterService.cs
│   └── DeviceInventoryService.cs
├── CODING_STANDARDS.md
├── PROJECT_CONTEXT.md
└── wpf_xaml_ui_design_standards.md
```

### Quy ước tổ chức giao diện

- Trong gói tích hợp Settings hiện tại, `Views/` nằm trực tiếp dưới thư mục project, cùng cấp với `Models/` và `Services/`.
- `MainWindow.xaml`, `SettingsWindow.xaml`, `TcpPortTesterWindow.xaml` và `DeviceInventoryWindow.xaml` cùng code-behind tương ứng nằm trong `Views/`.
- `App.xaml.cs` mở `MainWindow` trong `OnStartup` và ghi lỗi vào `%LOCALAPPDATA%\NetworkTools\startup-error.log`. Nếu `App.xaml`/`App.xaml.cs` của repository có logic khởi động tùy chỉnh, hãy hợp nhất thay vì ghi đè mù quáng.
- Namespace và `x:Class` vẫn là `NetworkTools`; đường dẫn thư mục không yêu cầu đổi namespace.
- `Models/` chứa cấu trúc dữ liệu; `Services/` chứa logic nghiệp vụ/kỹ thuật. `InventoryDevice` biểu diễn một bản ghi inventory; `DeviceInventoryService` chịu trách nhiệm tải/lưu và hợp nhất dữ liệu scan với danh mục. Không đặt thuật toán quét mạng, tính subnet hoặc lưu trữ dữ liệu trong XAML.
- Với WPF SDK-style project, XAML được tự phát hiện theo mặc định; không thêm lại cùng một file vào `.csproj` nếu đã dùng wildcard mặc định.

> Đây là bản đồ thành phần đã biết và cấu trúc mục tiêu được khuyến nghị, không khẳng định là danh sách đầy đủ của repository. Khi tiếp tục, đối chiếu với cây thư mục thực tế và tên class/property; không tự ý đổi đường dẫn hoặc tạo file trùng chức năng.



## 2A. Tiêu chuẩn thiết kế giao diện — áp dụng từ 2026-10-24

### Nguồn quy tắc

- `CODING_STANDARDS.md`: quy tắc cốt lõi phải tuân thủ khi sửa code và XAML, bao gồm design tokens và checklist nghiệm thu UI.
- `wpf_xaml_ui_design_standards.md`: tài liệu tham chiếu đầy đủ cho spacing, typography, kích thước control, bố cục theo tình huống, DataGrid, accessibility và Design System.
- `AI_UI_LAYOUT_RULES.md` quy định AI phải ưu tiên không gian theo các vùng chính/phụ do người dùng chỉ định, điều chỉnh mức trang trí theo từ khóa “tối giản” hoặc “làm đẹp”, đồng thời giữ riêng vai trò của danh sách scan và danh mục thiết bị lâu dài.
- Khi tài liệu có giá trị khuyến nghị khác nhau theo ngữ cảnh, ưu tiên yêu cầu cụ thể của người dùng, khả năng đọc/thao tác và kiểm thử thực tế; giữ bộ token nhất quán nhưng không áp máy móc tỉ lệ mặc định.

### Đã áp dụng vào `Views/MainWindow.xaml` trong gói cập nhật

- Bố cục theo ưu tiên người dùng: `LAN Device Discovery Pro` và bảng kết quả là khu vực chính bên phải; bảng nhận phần lớn chiều cao còn lại. `Subnet calculator` và `Kết quả subnet` là khu vực phụ trong sidebar 300 DIP bên trái.
- Dùng `Segoe UI`, các mức chữ có thứ bậc và màu semantic tập trung trong `Window.Resources`.
- Thêm token spacing dùng lại; điều chỉnh padding/margin theo thang 4/8/12/16/24/32 DIP ở các vùng chính.
- Chuẩn hóa control input/button và DataGrid theo kích thước desktop; DataGrid bật virtualization, header rõ ràng và hỗ trợ tooltip khi nội dung cell bị cắt.
- Giữ các tên control đang dùng trong code-behind: `txtIpAddress`, `btnCalculate`, `txtResult`, `txtScanCidr`, `txtTimeoutMs`, `txtConcurrency`, `btnStartScan`, `btnStopScan`, `lblScanStatus`, `prgScanProgress`, `dgScanResults`.
- Giữ các handler `BtnCalculate_Click`, `BtnStartScan_Click`, `BtnStopScan_Click`; bổ sung `btnExportCsv`/`BtnExportCsv_Click` cho xuất báo cáo. Không đổi tên control đang được code-behind sử dụng.
- Giữ focus indicator cho điều hướng bàn phím và dùng nhãn trạng thái bằng chữ cùng màu.
- `DeviceInventoryWindow` dùng sidebar tối giản bên trái với hai mục điều hướng riêng: `Danh sách scan` và `Thông tin thiết bị`; vùng nội dung bên phải đổi theo mục được chọn.
- Mục `Thông tin thiết bị` trình bày các bản ghi thành danh sách thẻ dọc; ưu tiên IP (lớn nhất), hostname, hãng, trạng thái/MAC, loại thiết bị, TCP ports và thời điểm thấy gần nhất theo thứ bậc giảm dần.
- Các số liệu tổng hợp được tính từ dữ liệu inventory đang lưu: tổng bản ghi, trạng thái `Online` gần nhất trong dữ liệu, có MAC và chưa phân loại. Không hard-code số liệu.

### Trạng thái kiểm chứng giao diện

- Đã kiểm tra XAML như XML và đối chiếu tên control/event với code-behind được cung cấp trong gói cập nhật.
- **Chưa được xác nhận:** build WPF thực tế, mở cửa sổ trong Windows, không có binding/resource errors và kiểm thử Display Scaling 100%/125%/150%. Cần chạy `dotnet build` và `dotnet run` trên máy phát triển trước khi coi UI refresh là đã nghiệm thu.
- Trong gói tích hợp hiện tại, các cửa sổ đã được đặt trong `Views/`; `App.xaml.cs` chủ động khởi tạo cửa sổ chính, không dùng `StartupUri`; tránh khai báo file XAML trùng trong project.


## 3. Chức năng hiện có và phần vừa cập nhật

### 3.1. TCP Port Tester (thêm ngày 2026-10-24)

- Mở qua nút `TCP Port Tester` trong `Views/MainWindow.xaml`; cửa sổ không modal.
- Nhập IP/hostname cùng một port, nhiều port phân cách dấu phẩy/chấm phẩy/khoảng trắng hoặc dải như `8000-8010`.
- Có preset máy in mạng (`9100`, `515`, `631`, `80`, `443`), RAW 9100, Web/API và server phổ biến.
- Giới hạn 256 port mỗi lượt, concurrency 1–64, timeout 1–60000 ms; hỗ trợ hủy, giữ kết quả một phần và xuất CSV.
- `Open`: TCP handshake thành công; `Closed`: kết nối bị từ chối rõ ràng; `Timeout`: không kết luận cổng đóng vì firewall có thể lọc gói.
- `TcpPortTesterService` thực hiện kết nối TCP bằng `TcpClient`; không giả lập dữ liệu.

### 3.2. Tính toán subnet

- `NetworkCalculator` được gọi từ `Views/MainWindow.xaml.cs` để tính các thông số subnet.
- Code-behind lấy input từ giao diện, gọi service và hiển thị kết quả; thuật toán tính toán thuộc service, không đặt trong XAML.

### 3.2. Network scanner

- Đã có `NetworkScanner` phục vụ quét địa chỉ mạng bằng ICMP và xử lý đầu vào CIDR theo implementation hiện có.
- Quét ICMP thật theo CIDR, có giới hạn timeout/concurrency và hủy bằng `CancellationToken`.
- Đã cập nhật cách điều phối thành worker pool hữu hạn (`min(maxConcurrency, số host)`), tránh tạo một `Task` cho từng địa chỉ trong dải lớn; kết quả hoàn tất được trả theo thứ tự IPv4.
- Tiến độ vẫn dùng `ScanProgressInfo`; kết quả được ghi nhận đồng bộ trước khi cập nhật UI qua Dispatcher, giúp lưu lại dữ liệu đã có khi người dùng nhấn Stop.
- Các trạng thái được phân loại thành `Online`, `Timed out`/`No reply` và `Error`. Không phản hồi ICMP không khẳng định thiết bị không tồn tại.

### 3.3. Kết nối giao diện với service

Các control hiện có trong cửa sổ quét gồm:

- `btnStartScan`: bắt đầu quét, gắn với `BtnStartScan_Click`.
- `btnStopScan`: yêu cầu dừng quét, gắn với `BtnStopScan_Click`.
- `dgScanResults`: hiển thị danh sách kết quả trả về.
- `lblScanStatus`: hiển thị trạng thái quét.
- `prgScanProgress`: hiển thị tiến độ.
- `btnExportCsv`: mở hộp thoại lưu CSV UTF-8 khi đã có kết quả.
- Các ô nhập CIDR, timeout và concurrency được kiểm tra giới hạn và truyền cho service.

Code-behind quản lý `CancellationTokenSource`, ghi nhận kết quả hoàn thành trên callback progress thread-safe và cập nhật control trên UI Dispatcher. Khi quét bị hủy hoặc gặp lỗi, danh sách được phục hồi từ các kết quả thực sự đã nhận; callback còn chờ từ lượt cũ không được phép ghi đè UI sau khi phiên quét kết thúc.

### 3.4. Xuất CSV

- Thêm `Services/CsvExportService.cs`; không cần thêm thư viện bên ngoài.
- `btnExportCsv` chỉ hoạt động khi có kết quả và xuất cả danh sách hoàn tất hoặc một phần đã thu thập được trước khi hủy.
- CSV gồm `ScanCidr`, `TimeoutMs`, `MaxConcurrency`, `IPv4Address`, `Status`, `IsAlive`, `RoundtripTimeMs`, `Details`.
- File được ghi bằng UTF-8 BOM (hỗ trợ mở trực tiếp bằng Excel), CRLF và escaping trường có dấu phẩy, dấu nháy kép hoặc xuống dòng; số liệu dùng invariant culture.

### 3.5. Build, run và Git

- **Đã kiểm thử:** Người dùng xác nhận `dotnet build` không có lỗi.
- **Chưa xác nhận giao diện:** Người dùng báo `dotnet run` trả về CMD mà không hiển thị cửa sổ dù `dotnet build` thành công; không coi hành vi khởi động là đạt cho đến khi xác nhận cửa sổ mở thực tế. `App.xaml.cs` có ghi log lỗi tại `%LOCALAPPDATA%\NetworkTools\startup-error.log`.
- **Đã hoàn tất:** Người dùng xác nhận đã push các thay đổi code lên GitHub.
- **Chưa được xác nhận:** Các tình huống quét thực tế, dừng quét, CIDR/input sai và kết quả ping trên mạng thật chưa được báo cáo là đã kiểm thử thành công. Không đánh dấu các mục này là pass cho đến khi có xác nhận.


### 3.6. Liquid Glass Context Menu (2026-10-24)

- Nhấn chuột phải trên vùng làm việc của MainWindow để mở popup tùy chỉnh tại vị trí chuột.
- Popup có nền alpha/translucent, gradient phản sáng, viền trắng mảnh và bóng; khi mở, nội dung cửa sổ chủ được blur nhẹ và tint xấp xỉ 10%, rồi khôi phục khi đóng.
- Các thao tác: tính subnet; bắt đầu/dừng quét; mở TCP Port Tester; xuất CSV; sao chép IP được chọn hoặc toàn bộ IP; chọn tất cả kết quả; xóa kết quả; mở Settings.
- `Escape` đóng popup; nhấn ngoài popup cũng đóng. Nhấn chuột phải trong TextBox/PasswordBox vẫn để WPF xử lý menu chỉnh sửa mặc định.
- `DataGrid` dùng extended selection để chọn nhiều dòng. Khi nhấn phải lên một hàng chưa được chọn, hàng đó được chọn; khi nhấn phải lên một hàng đã nằm trong selection, selection được giữ.
- Hiệu ứng là glass-style trong nội dung WPF ứng dụng, không phải OS-level Acrylic/Mica hay blur desktop.
- Chưa xác nhận build/runtime thực tế; cần chạy build và kiểm tra tương tác popup trên Windows.

## 4. Việc còn cần làm / kiểm thử tiếp theo

### Ưu tiên 1 — Kiểm thử chức năng quét

- [ ] Quét một CIDR nhỏ trong mạng được phép kiểm thử; xác nhận danh sách IP và kết quả hiển thị đúng.
- [ ] Kiểm tra các cột trong `dgScanResults` khớp với binding/model hiện tại (IP, trạng thái, thời gian phản hồi và chi tiết nếu có).
- [ ] Kiểm tra `prgScanProgress` và `lblScanStatus` trong khi quét, khi hoàn tất và khi bị hủy.
- [ ] Nhấn Stop khi quét đang chạy; xác nhận tác vụ kết thúc có kiểm soát, toàn bộ kết quả đã nhận vẫn còn và trạng thái/nút giao diện trở về đúng.
- [ ] Thử CIDR sai, input bỏ trống, timeout/concurrency không hợp lệ; xác nhận có thông báo phù hợp và ứng dụng không crash.
- [ ] Kiểm tra host không trả lời ICMP. Ping thất bại không chứng minh chắc chắn thiết bị không tồn tại vì firewall hoặc chính sách mạng có thể chặn ICMP.
- [ ] Kiểm tra callback progress cũ không ghi đè kết quả của lượt quét mới.
- [ ] Kiểm tra worker pool không chạy vượt giới hạn concurrency và quét dải tới giới hạn 65.536 host không tạo task cho từng host.
- [ ] Xuất CSV khi quét hoàn tất; xác nhận header, số dòng, tiếng Việt, giá trị trống và ký tự phức tạp trong `Details`.
- [ ] Xuất CSV sau khi bấm Stop; xác nhận file chứa toàn bộ kết quả đã thu nhận trước khi hủy.
- [ ] Hủy hộp thoại Save As; xác nhận ứng dụng không báo lỗi và dữ liệu trên bảng không đổi.
- [ ] Mở Device Inventory và xác nhận hai mục `Danh sách scan` / `Thông tin thiết bị` điều hướng đúng.
- [ ] Quét lại cùng IP và xác nhận inventory hợp nhất chứ không tạo bản ghi trùng theo IP; loại thiết bị, ghi chú và `FirstSeen` được giữ.
- [ ] Đổi loại thiết bị, lưu, đóng/mở cửa sổ rồi xác nhận dữ liệu còn lại trong `%LOCALAPPDATA%\NetworkTools\device-inventory.json`.
- [ ] Xác nhận bộ đếm lấy từ record thật, CSV có phân loại và FirstSeen/LastSeen.
- [ ] Thử file JSON lỗi hoặc không có quyền; xác nhận lỗi đọc/lưu không bị nhầm thành thao tác thành công.

### Ưu tiên 2 — Rà soát và hoàn thiện

- [ ] Đối chiếu `Views/MainWindow.xaml`, `Views/MainWindow.xaml.cs`, `NetworkScanner.cs` và các model để xác nhận event handler, chữ ký method và binding.
- [ ] Kiểm tra CIDR lớn, timeout và concurrency theo giới hạn đang được service áp dụng.
- [ ] Kiểm tra `.gitignore` có loại `bin/`, `obj/` và file cục bộ/secret thích hợp.
- [ ] Sau khi cập nhật hai tài liệu trong repository, chạy lại `git diff`, `dotnet build`, rồi commit/push tài liệu.

### Backlog chưa xác nhận đã triển khai

- Chưa có xác nhận về hỗ trợ IPv6.
- Đã bổ sung xuất CSV và lưu Device Inventory dạng JSON cục bộ; cả hai cần kiểm thử thủ công trên Windows. Chưa có lịch sử scan độc lập theo từng phiên, đồng bộ inventory qua nhiều máy hoặc logging giám sát lâu dài được xác nhận.
- Chưa có xác nhận về unit test hoặc automated integration test.
- Các mục backlog chỉ thực hiện khi được yêu cầu hoặc sau khi thống nhất phạm vi.

## 5. Quy trình tiếp tục phát triển

1. Đọc `PROJECT_CONTEXT.md`, `CODING_STANDARDS.md` và các file source liên quan.
2. Kiểm tra trạng thái Git và diff trước khi sửa.
3. Giữ logic kỹ thuật trong `Services`, để `Views/MainWindow.xaml.cs` điều phối giao diện.
4. Dùng `async`/`await`, cancellation và giới hạn concurrency phù hợp; scan dùng ICMP thật, không dùng dữ liệu giả.
5. Thực hiện thay đổi nhỏ, theo từng bước; không viết lại toàn bộ project khi không cần thiết.
6. Chạy `dotnet build`, `dotnet run` và kiểm thử chức năng liên quan.
7. Ghi rõ trong tài liệu điều gì đã triển khai, điều gì đã kiểm thử và điều gì còn pending.
8. Trước commit, kiểm tra `git status`, `git diff` và `git diff --cached`; sau push, xác nhận đúng repository/branch.

## 6. Nhật ký cập nhật

### 2026-10-24

- Kết nối `btnStartScan` và `btnStopScan` với event handler trong `Views/MainWindow.xaml.cs`.
- Gọi service quét mạng từ UI và hiển thị kết quả qua `dgScanResults`.
- Cập nhật trạng thái và tiến độ qua `lblScanStatus` và `prgScanProgress`.
- Người dùng xác nhận `dotnet build` và `dotnet run` đều không có lỗi.
- Người dùng xác nhận đã push thay đổi code lên GitHub.
- Kiểm thử quét thực tế, dừng quét và input không hợp lệ vẫn cần được xác nhận riêng.

### Bổ sung 2026-10-24 — Design standards

- Tích hợp tóm tắt UI/UX vào `CODING_STANDARDS.md`; giữ nguyên tài liệu chi tiết `wpf_xaml_ui_design_standards.md` làm nguồn tham chiếu.
- Chuẩn bị `Views/MainWindow.xaml` theo design system và tên control hiện có.
- XML parse và đối chiếu handler/control được thực hiện trong quá trình tạo gói; WPF build/runtime và kiểm tra hiển thị vẫn pending.

### Bổ sung 2026-10-24 — Hoàn thiện scanner và CSV (chưa nghiệm thu runtime)

- Cập nhật `NetworkScanner` sang worker pool có giới hạn để tránh tạo một task trên mỗi địa chỉ; thêm `ConfigureAwait(false)` cho tác vụ mạng trong service.
- Chuẩn hóa kiểm tra timeout/concurrency ở giao diện theo giới hạn service.
- Khi dừng hoặc xảy ra lỗi, khôi phục các kết quả ICMP đã thu nhận được, kể cả khi callback cập nhật UI còn đang chờ.
- Thêm `btnExportCsv` và `CsvExportService` với UTF-8 BOM, header chứa ngữ cảnh cấu hình, escaping CSV và định dạng số không phụ thuộc locale.
- XAML đã được kiểm tra cú pháp XML và đối chiếu handler/control bằng kiểm tra tĩnh. Chưa chạy được `dotnet build`/`dotnet run` trong môi trường tạo file vì không có `dotnet` CLI; cần kiểm thử trên Windows.


### Bổ sung 2026-10-24 — Settings modal

- Thêm nút Cài đặt trong `Views/MainWindow.xaml`.
- Thêm `Views/SettingsWindow.xaml` và code-behind với sidebar tìm kiếm, trang cấu hình, footer Lưu/Hủy, và tỷ lệ cửa sổ 3:4.
- Thêm overlay tint 10% cùng `BlurEffect` radius 4 trên nội dung cửa sổ chính khi hộp thoại mở; khôi phục effect/opacity/visibility trong `finally`.
- Thêm `AppSettings` và `AppSettingsService` để lưu 4 tùy chọn ở LocalAppData.
- Tích hợp settings vào giá trị khởi tạo timeout/concurrency, mật độ DataGrid và tùy chọn tự mở CSV.
- Kiểm tra XML, event handler và StaticResource tĩnh đã thực hiện; WPF build/runtime chưa được xác nhận do môi trường hiện tại không có .NET CLI.


## TCP Port Tester (2026-10-24)
- View: `Views/TcpPortTesterWindow.xaml` / `Views/TcpPortTesterWindow.xaml.cs`.
- Model: `Models/TcpPortTestResult.cs`.
- Service: `Services/TcpPortTesterService.cs`, tests TCP with `TcpClient.ConnectAsync`, timeout and cancellation.
- Entry point is a button in `Views/MainWindow.xaml`; the tester is modeless and can remain open alongside the subnet calculator/scanner.
- Supports host/IP, port lists and ranges, printer/server/web presets, bounded concurrency, progress, cancellation and CSV export.
- Result semantics: Open = successful TCP connection; Closed = explicit connection refusal; Timeout = inconclusive for port-closed diagnosis.


## 4. Entry point và log khởi động

- `App.xaml.cs` khởi tạo `MainWindow` trực tiếp trong `OnStartup`; không phụ thuộc `StartupUri`.
- Lỗi khởi động được ghi vào `%LOCALAPPDATA%\NetworkTools\startup-error.log`; lỗi dispatcher chưa xử lý được thông báo bằng hộp thoại.
- Đây là lớp chẩn đoán bổ sung, không thay thế việc đọc stack trace; nếu vẫn thoát im lặng cần kiểm tra output `dotnet run --verbosity diagnostic`.

## Cập nhật 2026-10-26 — LAN Device Discovery Pro

Network Scanner đã được mở rộng bằng `DeviceDiscoveryService` (không thay thế `NetworkScanner`):
- Pha 1 tiếp tục quét ICMP và giữ nguyên `HostScanResult.IsAlive`, `Status` và `RoundtripTimeMs`.
- Pha 2 tùy chọn tra reverse DNS; đọc MAC từ Windows ARP table qua IP Helper API; ánh xạ OUI từ registry IEEE cục bộ; kiểm tra các TCP port do người dùng cấu hình.
- Hiển thị thêm Hostname, MAC Address, Manufacturer, TCP RTT và TCP ports mở. TCP RTT là thời gian nhanh nhất trong các kết nối TCP thành công.
- `OuiVendorLookupService` cache registry tại `%LOCALAPPDATA%\NetworkTools\oui.csv`; nút Cập nhật OUI tải nguồn `https://standards-oui.ieee.org/oui/oui.csv`.
- Port probing có giới hạn tổng concurrency, tối đa 64 port/lượt, timeout mặc định 350 ms. Dò IP không phản hồi Ping là tùy chọn; nếu dải trên 1.024 IP, UI yêu cầu xác nhận.
- CSV hiện xuất thêm hostname, MAC, nhà sản xuất theo OUI, port mở, trạng thái port đã quét và TCP RTT.

### Giới hạn cần nhớ
- MAC qua ARP chỉ phản ánh thiết bị trên link Layer 2 của máy chạy công cụ; host ở subnet khác thường không hiện MAC thật.
- Hostname phụ thuộc reverse DNS; OUI chỉ tra được khi cache đã tải và MAC có sẵn.
- Chỉ các TCP port trong danh sách nhập mới được kiểm tra. `Open` nghĩa là TCP connect đã thành công; `None detected` không chứng minh máy đích hoàn toàn offline.
- Chưa có xác nhận build/runtime Windows cho phiên tích hợp này. Trước khi commit, chạy `dotnet clean`, `dotnet build`, `dotnet run`, thử dải nhỏ /24, thử Stop và thử CSV.


## Cập nhật 2026-10-26 — Ưu tiên không gian vùng chính/phụ

- Bố cục `Views/MainWindow.xaml` được tổ chức lại theo sidebar phụ bên trái và vùng làm việc chính bên phải.
- `LAN Device Discovery Pro` nằm ở hàng `Auto` phía trên; `Kết quả quét mạng` nằm ở hàng `*` để nhận toàn bộ chiều cao còn lại. Bảng không còn bị cân diện tích gần bằng panel nhập liệu.
- `Subnet calculator` và `Kết quả subnet` được đưa vào sidebar rộng 300 DIP; kết quả subnet có chiều cao giới hạn và vùng text cuộn, nhằm không cạnh tranh diện tích với bảng thiết bị.
- Tạo `AI_UI_LAYOUT_RULES.md` và đưa quy tắc ưu tiên chính/phụ, minimal khi yêu cầu tối giản, high-polish khi yêu cầu làm đẹp vào `CODING_STANDARDS.md` và `wpf_xaml_ui_design_standards.md`.
- Static XML/XAML, sự tồn tại/duy nhất của control, và đối chiếu event handler đã được kiểm tra. Build WPF, hiển thị thật và scaling còn cần xác nhận trên Windows.

## Cập nhật 2026-10-26 — Device Inventory / Quản lý danh mục thiết bị

### File và trách nhiệm
- `Models/InventoryDevice.cs`: bản ghi thiết bị gồm `IpAddress`, `Hostname`, `MacAddress`, `Manufacturer`, `DeviceType`, `OpenTcpPorts`, `Status`, `PingMs`, `FirstSeen`, `LastSeen` và `Notes`.
- `Services/DeviceInventoryService.cs`: tải/lưu danh mục JSON và hợp nhất quan sát từ `HostScanResult`.
- `Views/DeviceInventoryWindow.xaml` / `.xaml.cs`: cửa sổ quản lý inventory, sidebar trái, các bộ đếm, bảng scan, thẻ thiết bị, tìm kiếm, phân loại và xuất CSV.
- `Views/MainWindow.xaml` / `.xaml.cs`: có nút mở cửa sổ thiết bị và truyền các kết quả scan hiện có sang cửa sổ inventory.

### Lưu trữ và hợp nhất dữ liệu
- Đường dẫn dữ liệu cục bộ: `%LOCALAPPDATA%\NetworkTools\device-inventory.json`.
- `DeviceInventoryService.Save` serialize JSON có định dạng dễ đọc, ghi file tạm rồi chuyển file tạm thành file chính nhằm giảm nguy cơ để lại file dở dang khi lưu.
- Khi khởi tạo cửa sổ inventory, ứng dụng tải dữ liệu đã lưu rồi hợp nhất kết quả scan đang có theo `IpAddress`. `LastSeen`, trạng thái và những trường quan sát từ mạng được cập nhật; các trường do người dùng quản lý như `DeviceType`, `Notes` và `FirstSeen` cần được giữ lại khi bản ghi đã tồn tại.
- `Danh sách scan` và `Thông tin thiết bị` là hai mục điều hướng/hiển thị riêng. Trong implementation hiện tại chúng cùng dựa trên collection inventory đã được hợp nhất; `Danh sách scan` tập trung vào dạng bảng/IP và `Thông tin thiết bị` tập trung vào thẻ có phân loại. Chưa phải hai kho dữ liệu độc lập hay lịch sử từng phiên scan.
- Danh mục được tự lưu khi có kết quả scan mới; khi người dùng đổi loại thiết bị, cần bấm `Lưu thay đổi` để ghi chỉnh sửa.

### Phân loại và hiển thị
- Loại thiết bị được người dùng chọn thủ công: `Máy tính`, `Máy tính công nghiệp`, `Máy in`, `Switch`, `Router Wi-Fi`, `Access Point`, `Firewall`, `Switch core`, `Laptop`, `Điện thoại`, `Camera`, `Server`, `Khác`, `Chưa phân loại`.
- Thẻ thiết bị đặt IP ở kích thước nổi bật nhất, kế đến hostname; hãng, trạng thái và MAC ở cấp thứ hai; loại thiết bị, port mở và `LastSeen` cung cấp thông tin hỗ trợ với độ nhấn thấp hơn.
- Các bộ đếm hiện có: tổng bản ghi, số bản ghi có trạng thái `Online`, số bản ghi có MAC và số bản ghi `Chưa phân loại`. Đây là số liệu từ inventory, không phải kiểm kê vật lý tuyệt đối hay trạng thái online real-time.
- CSV xuất các trường IP, hostname, MAC, hãng, loại thiết bị, trạng thái, Ping RTT, TCP ports, thời điểm thấy đầu tiên/cuối cùng và ghi chú.

### Giới hạn và công việc cần nhớ
- Khóa hợp nhất hiện tại là IP. Nếu DHCP cấp lại IP, thiết bị thay thế xuất hiện tại IP cũ hoặc có IP conflict, một bản ghi có thể đại diện nhầm cho hai thiết bị vật lý. Không khẳng định tổng số IP record là tổng thiết bị vật lý duy nhất.
- Phân loại thiết bị hiện là do người dùng chọn; không có xác minh loại thiết bị tự động qua SNMP, Active Directory, LLDP hoặc CMDB.
- Bộ đếm `Online` lấy từ trạng thái lưu trong inventory được cập nhật ở lượt quét gần nhất, không phải giám sát real-time.
- `Load()` hiện trả về danh sách rỗng khi file chưa tồn tại hoặc phát sinh lỗi đọc/deserialize. Cần xem xét bổ sung logging/thông báo rõ lỗi đọc để tránh nhầm “không đọc được dữ liệu” với “inventory chưa có thiết bị”.
- Chưa xác nhận build/runtime Windows cho bản cập nhật này. Cần kiểm thử load/save JSON, giữ loại/notes khi quét lại, thêm/sửa loại, tìm kiếm, xuất CSV, file JSON hỏng hoặc không có quyền ghi, cùng bố cục DPI/resize.

### Checklist nghiệm thu Device Inventory
- [ ] Quét một dải mạng nhỏ và xác nhận bản ghi mới được hợp nhất vào inventory.
- [ ] Quét lại cùng dải và xác nhận không tự tạo bản ghi trùng cho cùng IP.
- [ ] Gán loại thiết bị/ghi chú, lưu, đóng mở ứng dụng và xác nhận dữ liệu còn lại.
- [ ] Xác nhận `FirstSeen` và phân loại/ghi chú không bị ghi đè khi quét lại; `LastSeen` và dữ liệu scan được cập nhật.
- [ ] Kiểm tra cả `Danh sách scan` và `Thông tin thiết bị`, tìm kiếm, bộ đếm và xuất CSV.
- [ ] Kiểm thử IP đổi thiết bị/DHCP/IP conflict và ghi nhận giới hạn hợp nhất theo IP.
- [ ] Kiểm tra lỗi đọc/ghi `device-inventory.json`; lỗi không được báo là lưu thành công.
- [ ] Chạy `dotnet build` và `dotnet run` trên Windows, rồi kiểm tra scaling 100%, 125%, 150%.
