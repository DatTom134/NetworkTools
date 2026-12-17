# PROJECT_CONTEXT: NetworkTools

**Cập nhật gần nhất:** 2026-10-31 — thêm bộ lọc cho các danh sách và Ping lại một/nhiều IP theo selection ở Scan Results, Device Inventory và Infrastructure Management; có service ICMP riêng, cancellation, tiến độ và giới hạn concurrency (build/runtime vẫn cần kiểm thử trên Windows).  
**Trạng thái hiện tại:** Source tích hợp có scanner/CSV/Settings, TCP Port Tester, Liquid Glass context menu, LAN Device Discovery Pro, Device Inventory, sidebar A/B, Infrastructure Management, bộ lọc danh sách và Ping lại theo nhóm IP được chọn. Đã chạy kiểm tra tĩnh XML/XAML và đối chiếu event handler; chưa có xác nhận build/runtime Windows cho bản mới.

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
├── App.xaml
├── App.xaml.cs
├── Views/
│   ├── MainWindow.xaml / MainWindow.xaml.cs
│   ├── DeviceInventoryView.xaml / DeviceInventoryView.xaml.cs  # UserControl trong MainWindow
│   ├── InfrastructureManagementView.xaml / InfrastructureManagementView.xaml.cs  # Quản lý hạ tầng
│   ├── SettingsWindow.xaml / SettingsWindow.xaml.cs
│   └── TcpPortTesterWindow.xaml / TcpPortTesterWindow.xaml.cs
├── Models/
│   ├── AppSettings.cs
│   ├── DeviceDiscoveryProgressInfo.cs
│   ├── DeviceDiscoveryResult.cs
│   ├── HostScanResult.cs
│   ├── InventoryDevice.cs
│   ├── InfrastructureNetworkSummary.cs
│   ├── InfrastructureDeviceTypeSummary.cs
│   ├── ScanProgressInfo.cs
│   ├── SubnetInfo.cs
│   └── TcpPortTestResult.cs
├── Services/
│   ├── AppSettingsService.cs
│   ├── CsvExportService.cs
│   ├── DeviceDiscoveryService.cs
│   ├── DeviceInventoryService.cs
│   ├── NetworkCalculator.cs
│   ├── NetworkScanner.cs
│   ├── OuiVendorLookupService.cs
│   ├── SelectedIpPingService.cs
│   └── TcpPortTesterService.cs
├── AI_UI_LAYOUT_RULES.md
├── CODING_STANDARDS.md
├── PROJECT_CONTEXT.md
└── wpf_xaml_ui_design_standards.md
```

### Quy ước tổ chức giao diện

- Trong gói tích hợp Settings hiện tại, `Views/` nằm trực tiếp dưới thư mục project, cùng cấp với `Models/` và `Services/`.
- `MainWindow.xaml`, `SettingsWindow.xaml`, `TcpPortTesterWindow.xaml`, `DeviceInventoryView.xaml` và `InfrastructureManagementView.xaml` cùng code-behind tương ứng nằm trong `Views/`. Hai trang inventory/management là UserControl nhúng vào vùng B của MainWindow, không mở cửa sổ riêng.
- `App.xaml.cs` mở `MainWindow` trong `OnStartup` và ghi lỗi vào `%LOCALAPPDATA%\NetworkTools\startup-error.log`. Nếu `App.xaml`/`App.xaml.cs` của repository có logic khởi động tùy chỉnh, hãy hợp nhất thay vì ghi đè mù quáng.
- Namespace và `x:Class` vẫn là `NetworkTools`; đường dẫn thư mục không yêu cầu đổi namespace.
- `Models/` chứa cấu trúc dữ liệu; `Services/` chứa logic nghiệp vụ/kỹ thuật. Không đặt thuật toán quét mạng hoặc tính subnet trong view.
- Với WPF SDK-style project, XAML được tự phát hiện theo mặc định; không thêm lại cùng một file vào `.csproj` nếu đã dùng wildcard mặc định.

> Đây là bản đồ thành phần đã biết và cấu trúc mục tiêu được khuyến nghị, không khẳng định là danh sách đầy đủ của repository. Khi tiếp tục, đối chiếu với cây thư mục thực tế và tên class/property; không tự ý đổi đường dẫn hoặc tạo file trùng chức năng.



## 2A. Tiêu chuẩn thiết kế giao diện — áp dụng từ 2026-10-24

### Nguồn quy tắc

- `CODING_STANDARDS.md`: quy tắc cốt lõi phải tuân thủ khi sửa code và XAML, bao gồm design tokens và checklist nghiệm thu UI.
- `wpf_xaml_ui_design_standards.md`: tài liệu tham chiếu đầy đủ cho spacing, typography, kích thước control, bố cục theo tình huống, DataGrid, accessibility và Design System.
- Khi tài liệu có giá trị khuyến nghị khác nhau theo ngữ cảnh, ưu tiên khả năng đọc/thao tác và kiểm thử thực tế; giữ một bộ token nhất quán thay vì áp máy móc mọi giá trị.

### Đã áp dụng vào `Views/MainWindow.xaml` trong gói cập nhật

- Bố cục dashboard cho công cụ subnet và quét ICMP; vùng kết quả chiếm phần không gian làm việc chính và bố cục dùng `Grid` cùng `Auto`/`*` sizing.
- Dùng `Segoe UI`, các mức chữ có thứ bậc và màu semantic tập trung trong `Window.Resources`.
- Thêm token spacing dùng lại; điều chỉnh padding/margin theo thang 4/8/12/16/24/32 DIP ở các vùng chính.
- Chuẩn hóa control input/button và DataGrid theo kích thước desktop; DataGrid bật virtualization, header rõ ràng và hỗ trợ tooltip khi nội dung cell bị cắt.
- Giữ các tên control đang dùng trong code-behind: `txtIpAddress`, `btnCalculate`, `txtResult`, `txtScanCidr`, `txtTimeoutMs`, `txtConcurrency`, `btnStartScan`, `btnStopScan`, `lblScanStatus`, `prgScanProgress`, `dgScanResults`.
- Giữ các handler `BtnCalculate_Click`, `BtnStartScan_Click`, `BtnStopScan_Click`; bổ sung `btnExportCsv`/`BtnExportCsv_Click` cho xuất báo cáo. Không đổi tên control đang được code-behind sử dụng.
- Giữ focus indicator cho điều hướng bàn phím và dùng nhãn trạng thái bằng chữ cùng màu.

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

### Ưu tiên 2 — Rà soát và hoàn thiện

- [ ] Đối chiếu `Views/MainWindow.xaml`, `Views/MainWindow.xaml.cs`, `NetworkScanner.cs` và các model để xác nhận event handler, chữ ký method và binding.
- [ ] Kiểm tra CIDR lớn, timeout và concurrency theo giới hạn đang được service áp dụng.
- [ ] Kiểm tra `.gitignore` có loại `bin/`, `obj/` và file cục bộ/secret thích hợp.
- [ ] Sau khi cập nhật hai tài liệu trong repository, chạy lại `git diff`, `dotnet build`, rồi commit/push tài liệu.

### Backlog chưa xác nhận đã triển khai

- Chưa có xác nhận về hỗ trợ IPv6.
- Đã bổ sung xuất CSV; cần kiểm thử thủ công trên Windows. Chưa có xác nhận về JSON, lịch sử scan hoặc logging bền vững.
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

## Persistent Device Inventory
The application includes a Device Inventory page with a minimal left sidebar and two distinct destinations: “Danh sách scan” for observed scan records and “Thông tin thiết bị” for persistent device cards. Device inventory is saved locally at `%LOCALAPPDATA%\NetworkTools\device-inventory.json`. Cards prioritize IP, hostname, manufacturer/MAC/status, and then open TCP ports/last-seen time. Users can classify devices as computer, industrial PC, printer, switch, Wi-Fi router, access point, firewall, core switch, laptop, phone, camera, server, other, or unclassified. The inventory merges new scan observations by IP while preserving manually selected device category and notes.


## Cập nhật 2026-10-26 — Điều hướng sidebar A/B

- MainWindow được tổ chức thành hai vùng cố định: **A — sidebar điều hướng bên trái** và **B — vùng nội dung chính bên phải**.
- Sidebar có hai mục điều hướng nội dung: `Danh sách scan` và `Thông tin thiết bị`. Chọn một mục sẽ thay đổi phần hiển thị bên phải; không tạo cửa sổ mới khi chuyển sang Thông tin thiết bị.
- `Danh sách scan` tập trung vào vùng nhập liệu quét và bảng kết quả; Subnet Calculator là công cụ phụ trong popup được mở từ nút trên header, không chiếm không gian thường trực. `Thông tin thiết bị` dùng `Views/DeviceInventoryView.xaml` / `.xaml.cs`, hiển thị số liệu tổng hợp và danh sách thẻ từ `DeviceInventoryService`.
- `TCP Port Tester` và `Cài đặt` ở nhóm Công cụ của sidebar vẫn gọi các chức năng hiện có (TCP tester là cửa sổ công cụ; Settings là modal). Hai mục này không thay thế hai mục điều hướng nội dung.
- `DeviceInventoryWindow.xaml` / `.xaml.cs` được loại khỏi cấu trúc mục tiêu để tránh hiểu nhầm inventory vẫn là một cửa sổ riêng.
- Đổi trang chỉ thay đổi `Visibility` và trạng thái điều hướng; không hợp nhất dữ liệu hoặc ghi JSON trong thao tác chuyển trang.
- Khi một lượt scan kết thúc (kể cả có kết quả một phần), `MainWindow` gọi `DeviceInventoryView.RefreshFromScanAsync()`. Việc hợp nhất dùng dictionary theo IP để tránh tìm tuyến tính lặp lại; snapshot JSON được ghi trên thread nền.
- Danh sách thẻ dùng `ListBox` + `VirtualizingStackPanel`, `CanContentScroll=True` và virtualization mode `Recycling`, để chỉ dựng các item cần hiển thị khi danh mục lớn.
- Static XML/XAML và kiểm tra event/control cần chạy lại sau refactor. WPF build/runtime chưa được xác nhận trong môi trường tạo source; cần kiểm thử trên Windows.


## Cập nhật 2026-10-30 — Infrastructure Management

- Thêm mục điều hướng `Quản lý hạ tầng` vào sidebar A/B. Trang là `Views/InfrastructureManagementView.xaml` / `.xaml.cs`, một `UserControl` nằm trong `MainPageHost`, không mở cửa sổ mới.
- Trang có ba chế độ: `Bảng` (DataGrid đầy đủ, virtualized), `Sơ đồ 2D` (nhóm thẻ theo CIDR) và `Phối cảnh 2.5D` (isometric blocks). Phối cảnh isometric là biểu diễn 2.5D trong WPF, không phải renderer 3D tương tác camera.
- Dashboard tính từ danh mục thiết bị đã lưu: tổng bản ghi, có xác nhận ICMP/TCP-open, TCP refused/RST riêng, không phản hồi trong lần kiểm tra mới nhất, chưa xác minh/dữ liệu cũ, số CIDR khác nhau; báo cáo chi tiết theo CIDR và loại thiết bị. Không tạo số liệu giả.
- Thêm/sửa thiết bị thủ công; chỉnh loại thiết bị, CIDR, hãng, MAC, vị trí và ghi chú; xuất báo cáo CSV. Loại thiết bị vẫn do kỹ thuật viên phân loại, không có tự động nhận diện loại phần cứng.
- `InventoryDevice` bổ sung `NetworkCidr`, `Location`, `LastProbeAt`, `LastProbeMethod`, `LastProbeSummary`, `LastStatusReason`. Các property mới tương thích JSON cũ do có giá trị mặc định/nullable.
- `DeviceInventoryService.MergeScanResults()` nhận CIDR scan và chuẩn hóa trạng thái theo bằng chứng: ICMP Echo Reply hoặc TCP handshake mở thành công => có xác nhận phản hồi; TCP Connection refused/RST được ghi trạng thái và thống kê riêng vì có thể do firewall/proxy trung gian; chỉ đếm port handshake thành công là port mở. Kiểm tra không có phản hồi => không phản hồi ở lần kiểm tra đó; lỗi mạng/DNS khi không có phản hồi tích cực => chưa xác minh. `LastSeen` chỉ cập nhật khi ICMP Echo Reply hoặc TCP handshake mở xác nhận; TCP refused/RST không được tính là thiết bị có xác nhận hoạt động và không tự cập nhật LastSeen của máy đích.
- Trạng thái có hiệu lực trong 15 phút; sau đó hiển thị `Dữ liệu cũ`, không tự suy ra offline. Bảng có phương pháp, thời điểm và lý do/bằng chứng. Timeout ICMP/TCP không chứng minh thiết bị đã tắt.
- Số lượng theo mạng được nhóm từ `NetworkCidr` gắn cho bản ghi trong lần scan gần nhất hoặc CIDR do kỹ thuật viên nhập. Bản ghi cũ chưa có CIDR nằm trong nhóm `Chưa gán dải mạng`. Không khẳng định đây là toàn bộ VLAN/subnet tồn tại nếu chưa được quét/khai báo. Tổng bản ghi hiện tính theo IP; một thiết bị có nhiều IP có thể bị đếm nhiều lần, còn hai thiết bị trùng IP có thể bị hợp nhất. Chưa có asset ID/serial để định danh vật lý ổn định.
- Sơ đồ giới hạn tối đa 80 node mỗi dải và 300 node tổng để bảo vệ UI; chế độ Bảng vẫn hiển thị tất cả bản ghi. Sơ đồ hiện là phân nhóm logic theo CIDR, chưa thể hiện liên kết vật lý switch-port.
- Cần SNMP/LLDP/CDP và credential được cấp quyền để có thể xác minh thiết bị mạng chuyên dụng, cổng switch, neighbor và topology vật lý. Chưa triển khai SNMP polling, LLDP/CDP, giám sát nền liên tục hoặc tự động phân loại thiết bị.
- `DeviceInventoryService` thêm khóa đồng bộ trong tiến trình để tránh hai view ghi đồng thời cùng file JSON; danh mục lớn được nạp bằng batch collection reset, file đọc/ghi trên worker thread.
- **Chưa nghiệm thu:** chưa có `dotnet build`/`dotnet run` và chưa đo hiệu năng trên Windows; cần test thao tác thêm/sửa/lưu, đổi trang, quét nhiều CIDR, dữ liệu cũ, lỗi ping/TCP, CSV và hiển thị bảng/sơ đồ ở vài nghìn bản ghi.


## Cập nhật 2026-10-30 — Quản lý hạ tầng (Infrastructure Management)

- Bổ sung mục `Quản lý hạ tầng` trong sidebar; đây là `UserControl` hiển thị trong vùng B của MainWindow, không mở cửa sổ quản lý riêng.
- Hỗ trợ quản lý các nhóm máy tính, máy tính công nghiệp, laptop, điện thoại, máy in, switch, switch core, router Wi-Fi, access point, firewall, camera, server, NAS và loại khác. Việc gán loại hiện do người dùng thực hiện; chưa tự nhận diện phần cứng.
- Chế độ `Bảng` hiển thị đầy đủ danh mục, có tìm kiếm/lọc và chỉnh sửa CIDR, hostname, loại thiết bị, hãng/MAC, vị trí và ghi chú. DataGrid bật row/column virtualization.
- Chế độ `Sơ đồ 2D` và `Phối cảnh 2.5D` nhóm node theo CIDR. 2.5D là mô hình isometric bằng WPF, không phải scene 3D tương tác camera. Sơ đồ bị giới hạn 80 node mỗi CIDR và 300 node tổng; bảng vẫn là chế độ xem đầy đủ.
- Dashboard thống kê số bản ghi thiết bị, thiết bị có xác nhận ICMP/TCP-open, TCP refused/RST riêng, thiết bị không phản hồi trong lần probe gần nhất, bản ghi chưa xác minh/dữ liệu cũ, số CIDR và số lượng theo loại/dải mạng. Nhóm `Không phản hồi` không đồng nghĩa thiết bị đã tắt; cột lý do cung cấp phương pháp, thời điểm và giới hạn phép kiểm tra.
- Trạng thái phân biệt nguồn evidence: `ICMP phản hồi`, `TCP có dịch vụ mở`, `TCP chủ động từ chối`, `Không phản hồi`, `Chưa xác minh` và `Dữ liệu cũ`. TCP refused/RST chỉ cho biết endpoint/firewall có phản hồi từ chối, không xác nhận chắc chắn máy đích đang hoạt động; không cộng vào KPI có xác nhận và `TcpRefusedPortCount` lưu số port RST ở lần TCP probe gần nhất (null nghĩa là lần gần nhất chưa quét TCP); `TcpRefusedCount` đếm số thiết bị có ít nhất một RST riêng theo CIDR. Đây không phải giám sát liên tục.
- Số lượng thiết bị hiện là số bản ghi theo IP, không phải số tài sản vật lý duy nhất. Nhiều IP trên cùng thiết bị có thể bị đếm nhiều lần; xung đột IP có thể bị hợp nhất. Cần asset ID/serial/verified MAC để định danh vững chắc.
- Sơ đồ chỉ nhóm logic theo CIDR, chưa khẳng định quan hệ cáp/uplink/switch-port. Cần SNMP/LLDP/CDP cùng thông tin truy cập được cấp quyền mới có thể xác minh physical topology.
- Dữ liệu dùng chung `%LOCALAPPDATA%\NetworkTools\device-inventory.json`; file được load/save trên worker thread và save qua snapshot. Khóa đồng bộ trong tiến trình bảo vệ các service instance cùng ghi file.
- `InfrastructureManagementView.SetPageActive()` dừng DispatcherTimer khi trang bị ẩn; chỉ cập nhật độ mới trạng thái mỗi phút khi trang đang hiển thị.
- Sự kiện `IsVisibleChanged`, `Loaded`, `Unloaded` đồng bộ vòng đời timer với trạng thái điều hướng.
- **Chưa nghiệm thu runtime:** đã chạy kiểm tra tĩnh XML/XAML, handlers, tài nguyên và dấu ngoặc; chưa có .NET SDK/WPF runtime trong môi trường tạo gói. Cần chạy `dotnet clean`, `dotnet build`, `dotnet run` trên Windows, kiểm tra các trạng thái và dữ liệu lớn.

- `DeviceDiscoveryService` phân biệt TCP port mở, TCP refused/RST (có phản hồi chủ động nhưng dịch vụ đóng), timeout và lỗi mạng/DNS. `TcpRespondedCount` phản ánh Open + Closed response; `OpenPortCount` vẫn chỉ phản ánh port mở. `TcpResponseTimeMs` là thời gian phản hồi TCP nhanh nhất, gồm cả mở/refused. CSV scan có thêm các bộ đếm này.

### Bổ sung 2026-10-30 — Phân tách TCP refused khỏi trạng thái hoạt động

- Dashboard có KPI riêng `TCP TỪ CHỐI / RST`. KPI `CÓ XÁC NHẬN` chỉ đếm ICMP Echo Reply hoặc TCP handshake mở thành công; RST/refused không được tính như máy đích chắc chắn hoạt động vì có thể do firewall/proxy trung gian.
- `Không phản hồi` nghĩa là không có phản hồi trong các phương pháp đã chạy ở lần kiểm tra gần nhất, không đồng nghĩa thiết bị đã tắt. Lỗi probe là `Chưa xác minh`; dữ liệu quá 15 phút là `Dữ liệu cũ`.
- Bản ghi khai báo thủ công đặt `LastSeen = DateTime.MinValue` cho tới khi có phản hồi thực tế; không tạo thời điểm nhìn thấy giả. `TcpRefusedPortCount` là nullable: null = chưa quét TCP trong lần gần nhất, 0 = đã quét nhưng không có RST, lớn hơn 0 = có port bị từ chối/RST.

- Điều hướng giữa các trang dùng dấu phiên bản file inventory (kích thước + LastWriteTimeUtc); nếu dữ liệu không đổi thì không đọc/deserialize JSON và không Reset collection lại. Nút Làm mới vẫn hỗ trợ force reload.


## Cập nhật 2026-10-30 — Bộ lọc danh sách và Ping lại nhóm IP được chọn

### Bộ lọc danh sách
- `Danh sách scan` (`Views/MainWindow.xaml`): tìm theo IP, trạng thái, hostname, MAC, hãng OUI, TCP ports, RTT và chi tiết; bộ lọc trạng thái riêng gồm Online, Timed out, No reply và Error; hiển thị số kết quả đang thấy/tổng kết quả.
- `Thông tin thiết bị` (`Views/DeviceInventoryView.xaml`): tìm theo IP, CIDR, hostname, MAC, hãng, loại thiết bị, trạng thái, lý do, vị trí và ghi chú; lọc riêng theo loại và trạng thái. Danh sách thẻ dùng ListBox + Extended selection + VirtualizingStackPanel.
- `Quản lý hạ tầng` (`Views/InfrastructureManagementView.xaml`): lọc bảng theo nội dung, loại và trạng thái; hai bảng báo cáo CIDR/loại thiết bị có textbox lọc riêng. Chế độ topology dùng cùng bộ lọc dữ liệu thiết bị.
- `TCP Port Tester` (`Views/TcpPortTesterWindow.xaml`): tìm theo target, port, trạng thái, thời gian và chi tiết; lọc trạng thái gồm Open, Closed, Timeout, DNS error, Network error và Error.

### Ping lại một IP hoặc một nhóm IP
- Thêm `Services/SelectedIpPingService.cs`. Service chỉ Ping những IPv4 được truyền vào, loại trùng, kiểm tra địa chỉ hợp lệ, giới hạn tối đa 4.096 IP/lượt và giới hạn concurrency tối đa 64. Không mở rộng thành scan CIDR.
- Có thể chọn một hàng để Ping một IP hoặc dùng Ctrl/Shift để chọn nhiều hàng/thẻ làm một nhóm tạm thời. Nút `Ping lại lựa chọn` chỉ kiểm tra selection hiện tại trong từng danh sách. Không cần tạo/saved group riêng.
- Tính năng có mặt ở `Danh sách scan`, danh sách thẻ `Thông tin thiết bị` và bảng `Quản lý hạ tầng`. Các màn hình này đều có nút Dừng; kết quả đã hoàn tất được giữ lại khi hủy, địa chỉ chưa chạy giữ nguyên dữ liệu lần kiểm tra trước.
- Trên 128 IP, giao diện hỏi xác nhận; một nhóm tối đa 4.096 IP. Concurrency của Ping theo nhóm được giới hạn process-wide ở 64 slot để các trang không cộng dồn vô hạn. Ở MainWindow, timeout/concurrency lấy từ thiết lập/ô cấu hình; ở Inventory/Infrastructure hiện dùng timeout 1.200 ms và concurrency 32.
- Sau Ping lại từ danh sách scan, các trường nhận diện trước đó (hostname/MAC/OUI/TCP ports) được giữ nguyên; chỉ cập nhật trạng thái ICMP, RTT và chi tiết ping. Các kết quả được đồng bộ lại vào inventory.
- Trạng thái `Timed out`/`No reply` chỉ thể hiện không nhận được ICMP Echo Reply trong timeout; không được diễn giải thành máy đã tắt/offline. `Error` cũng không được tính là trạng thái offline đã xác nhận.
- Selection là nhóm tạm thời của thao tác hiện tại; không phải nhóm thiết bị lưu bền vững. Nếu lọc khiến hàng đã chọn bị loại khỏi view, selection có thể thay đổi theo hành vi ICollectionView/WPF.

### Kiểm tra và giới hạn nghiệm thu
- Đã kiểm tra tĩnh XML/XAML và đối chiếu event handler của các view đã sửa; các tên control/filter và điểm gọi `SelectedIpPingService` được đối chiếu.
- Chưa chạy `dotnet build`/`dotnet run` hoặc benchmark trong môi trường tạo source vì không có .NET SDK/WPF runtime. Cần xác minh trên Windows: lọc từng danh sách, chọn một IP, chọn nhiều IP bằng Ctrl/Shift, Ping lại, Stop giữa chừng, xác nhận kết quả partial và kiểm tra dữ liệu nhận diện vẫn được giữ.


## Cập nhật 2026-10-31 — Subnet Calculator popup và bố cục scan responsive

- Chuyển `Subnet calculator` và `Kết quả subnet` khỏi bố cục thường trực. Nút `btnSubnetCalculator` trên header mở `SubnetCalculatorPopup`, neo theo vị trí nút; popup chứa `txtIpAddress`, `btnCalculate` và `txtResult`.
- Giữ nguyên thuật toán `NetworkCalculator.CalculateSubnet()` và handler `BtnCalculate_Click`; thao tác tính toán không thay đổi logic subnet hiện có. Menu chuột phải `Tính toán subnet` cũng mở popup rồi gọi lại handler hiện hữu.
- Popup đóng bằng nút X, phím `Esc` hoặc nhấn bên ngoài (`StaysOpen=False`). Chiều cao vùng cuộn được giới hạn theo chiều cao cửa sổ; popup căn mép phải theo nút để mở vào trong vùng nội dung.
- Ở phiên bản responsive đầu tiên, vùng nhập liệu LAN Device Discovery Pro dùng `WrapPanel`. Cách này đã được thay thế trong bản cập nhật 2026-10-31 mới hơn bằng `ScanInputGrid` với tỷ lệ cột rõ ràng và responsive theo chiều rộng thực tế; action buttons và tùy chọn được tách riêng.
- Bảng kết quả trải hết chiều rộng/chiều cao còn lại. Toolbar bộ lọc và thao tác Ping dùng `WrapPanel` để tự xuống dòng. DataGrid giữ IP và trạng thái là hai cột cố định (`FrozenColumnCount=2`); các cột thông tin còn lại có thể truy cập bằng thanh cuộn ngang, dữ liệu dài vẫn có tooltip.
- Cửa sổ hỗ trợ kích thước nhỏ hơn trước (`MinWidth=820`, `MinHeight=620`). `MainWindow_SizeChanged` điều chỉnh độ rộng sidebar, margin nội dung và chiều cao tối đa popup: dưới 1.000 DIP dùng bố cục compact.
- Đã đưa khai báo `DeviceTypeOptions` vào `DeviceInventoryView` để xử lý lỗi compiler `CS0103` đã được người dùng báo trước đó.
- **Chưa nghiệm thu runtime:** môi trường tạo source không có .NET SDK/WPF runtime; cần kiểm tra `dotnet build`, `dotnet run`, popup, resize và Display Scaling trên Windows. Không có benchmark thời gian hoặc xác nhận hiển thị thực tế được tuyên bố.


## Cập nhật 2026-10-31 — Căn chỉnh form nhập và dropdown UI

- Tái cấu trúc `Views/MainWindow.xaml` phần LAN Device Discovery Pro thành ba nhóm tách biệt: (A) trường cấu hình, (B) tùy chọn nhận diện, (C) nút thao tác và tiến độ. Nút `Cập nhật OUI` được chuyển khỏi hàng input sang action group cùng Start/Stop.
- Bố cục nhập liệu dùng `ScanInputGrid` và `ApplyScanInputLayout()` dựa trên chiều rộng thực tế. Từ 960 DIP trở lên: CIDR, Timeout, Concurrency, TCP Ports nằm trên một hàng với tỷ lệ `1.5*:0.72*:0.92*:2.2*`. Dưới breakpoint: CIDR và TCP Ports chiếm toàn chiều ngang riêng từng hàng; Timeout và Concurrency nằm cạnh nhau. Tên control và logic đọc input giữ nguyên.
- Tách hàng bộ lọc khỏi hàng thao tác Ping lại trong khu vực Kết quả quét; DataGrid chuyển xuống hàng co giãn `*`, vẫn giữ virtualization và hai cột IPv4/Status cố định.
- Tạo `Styles/ControlStyles.xaml`, merge từ `App.xaml` để ComboBox trong MainWindow, UserControl và cửa sổ công cụ dùng chung style bo góc. ComboBox có nền sáng dịu, viền nhẹ, focus/hover, dropdown trắng radius 10, shadow nhẹ; ComboBoxItem có hover/selected state.
- Chuẩn hóa button padding mặc định ở MainWindow: Primary `14,6`, Secondary `12,5`; action buttons của scan dùng padding compact `10–12,5`. TCP Port Tester và Settings button padding cũng giảm từ `16/18,0` về `14,6`.
- **Kiểm tra tĩnh:** tất cả XAML parse XML; đã rà soát 34 tên event handler MainWindow, không phát hiện handler thiếu; kiểm tra StaticResource trên các XAML không có key thiếu; xác nhận input grid có đủ control và DataGrid nằm ở row co giãn.
- **Chưa nghiệm thu runtime:** môi trường đóng gói không có .NET SDK/WPF runtime. Cần build/run Windows và thử resize ở 820 DIP, 960 DIP breakpoint, 1024/1360/1920 DIP; kiểm tra combo trong Inventory/Infrastructure/TCP Port Tester, keyboard navigation, selection binding và filter/ping actions.


## 2026-10-31 — Checkbox selection và Ping trong Scan Results

- `Views/MainWindow.xaml` bổ sung cột checkbox ở đầu `dgScanResults`; dấu tích accent và selected row background cùng phản ánh trạng thái chọn.
- Checkbox header chọn/bỏ chọn toàn bộ dòng đang hiển thị theo filter; toolbar có bộ đếm, nút `Bỏ chọn`, `Ping lại lựa chọn`, `Dừng Ping`; Ctrl+A chọn tất cả dòng trong view.
- Checkbox từng hàng bind TwoWay tới `DataGridRow.IsSelected`; nguồn selection logic vẫn là `dgScanResults.SelectedItems`, do đó không thêm cờ selection vào `HostScanResult`.
- `SelectedIpPingService` hiện có tiếp tục thực hiện Ping ICMP thật, có validation, deduplication, giới hạn concurrency, progress và cancellation.
- Sau Ping, metadata discovery (hostname/MAC/OUI/TCP ports) được bảo toàn; selection được khôi phục theo tập IP đã chọn.
- Đã kiểm tra tĩnh XAML/XML, các handler được tham chiếu và resource; chưa có build/runtime WPF thực tế trên Windows.


## 2026-10-31 — Checkbox selection trong bảng kết quả quét mạng

- `Views/MainWindow.xaml`: `dgScanResults` có cột checkbox riêng ở đầu bảng; checkbox header hỗ trợ none/partial/all và chọn/bỏ chọn tất cả hàng đang hiển thị theo bộ lọc; có nút Bỏ chọn.
- Checkbox hàng bind TwoWay tới `DataGridRow.IsSelected`; selection chính thức vẫn lấy từ `dgScanResults.SelectedItems`. Không thêm selection flag vào `HostScanResult`, inventory hoặc CSV.
- Hỗ trợ click hàng, checkbox, Ctrl/Shift và Ctrl+A. Ba cột checkbox/IP/trạng thái được giữ cố định khi cuộn ngang.
- `Ping lại lựa chọn` tiếp tục gọi `SelectedIpPingService.PingSelectedAsync`; chỉ ping đúng selection, có giới hạn, tiến độ và hủy. Metadata discovery được giữ lại khi cập nhật kết quả ICMP.
- Đã kiểm tra tĩnh 7 XAML files, 37 MainWindow event handlers, binding và tham chiếu service. Build/runtime và thao tác thực tế cần xác nhận trên Windows.


## Cập nhật 2026-11-02 — Mở Liquid Glass context menu tức thì

- Đổi hook của vùng làm việc từ `PreviewMouseRightButtonDown` sang `PreviewMouseRightButtonUp`: menu mở ngay khi hoàn tất thao tác click chuột phải, không yêu cầu giữ nút.
- Bỏ `Dispatcher.BeginInvoke(DispatcherPriority.Background)` khỏi đường mở menu; cập nhật trạng thái menu và đặt `LiquidContextPopup.IsOpen = true` đồng bộ trong cùng lượt input để tránh phải chờ hàng đợi UI ưu tiên thấp.
- Đặt `PopupAnimation="None"` cho Liquid Context Popup để loại bỏ độ trễ hiệu ứng fade. Popup Subnet Calculator vẫn giữ animation riêng.
- Bỏ `BlurEffect` khỏi thao tác mở context menu; chỉ giữ lớp tint nhẹ và bề mặt popup bán trong suốt/gradient/shadow. Blur Settings vẫn giữ nguyên.
- Nhấn phải trong `TextBox`/`PasswordBox` vẫn để WPF xử lý menu chỉnh sửa mặc định. Nhấn phải trên hàng kết quả vẫn chọn hàng phù hợp trước khi hiển thị menu; nếu hàng đã nằm trong selection thì giữ nguyên selection nhiều dòng.
- Chưa có WPF runtime trong môi trường đóng gói; cần xác nhận click vật lý, touchpad và thao tác trên DataGrid trong Windows.
