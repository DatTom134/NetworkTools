# PROJECT_CONTEXT: NetworkTools

**Cập nhật gần nhất:** 2026-10-24 — scanner, xuất CSV và Settings modal 3:4 đã được tích hợp vào gói source (runtime còn chờ kiểm thử).  
**Trạng thái hiện tại:** Người dùng xác nhận phiên bản trước đã qua `dotnet build` và `dotnet run`. Bản tích hợp scanner/CSV/Settings hiện tại đã qua kiểm tra tĩnh và XML parsing; chưa được build/chạy trên Windows và chưa được push lên GitHub.

## 1. Tổng quan dự án

- **Tên dự án:** NetworkTools
- **Công nghệ:** .NET, C#, WPF, XAML.
- **Mục tiêu:** Bộ công cụ desktop hỗ trợ kỹ sư hạ tầng/SysAdmin xử lý tác vụ mạng thực tế, trước mắt gồm tính toán IPv4 subnet và quét host trong mạng LAN.
- **Nguyên tắc phát triển:** Source hiện tại là nguồn sự thật. Trước khi sửa phải đọc file liên quan, giữ nguyên kiến trúc và hành vi đang hoạt động; không viết lại project hoặc thay đổi UI ngoài phạm vi yêu cầu.
- **Phân tách trách nhiệm:** XAML mô tả giao diện; `MainWindow.xaml.cs` điều phối UI; `Services` chứa logic xử lý; `Models` chứa dữ liệu trao đổi giữa các thành phần.

## 2. Cấu trúc và thành phần đã biết

```text
NetworkTools/
├── NetworkTools.csproj
├── App.xaml
├── App.xaml.cs
├── MainWindow.xaml                # Cửa sổ WPF hiện tại
├── MainWindow.xaml.cs
├── SettingsWindow.xaml            # Hộp thoại cài đặt 3:4
├── SettingsWindow.xaml.cs
├── CODING_STANDARDS.md
├── PROJECT_CONTEXT.md
├── wpf_xaml_ui_design_standards.md
├── Models/                        # Các model dữ liệu trao đổi giữa UI và service
│   ├── SubnetInfo.cs
│   ├── HostScanResult.cs
│   └── ScanProgressInfo.cs
└── Services/                      # Logic tính toán và xử lý mạng
    ├── NetworkCalculator.cs
    ├── NetworkScanner.cs
    └── CsvExportService.cs           # Xuất kết quả scanner ra CSV UTF-8
```

### Quy ước tổ chức giao diện

- Trong source được cung cấp, `MainWindow.xaml` và `MainWindow.xaml.cs` được giữ ở thư mục gốc; gói thiết kế này không tự di chuyển chúng.
- Nếu sau này muốn tách `Views/`, đặt thư mục này cùng cấp với `Models/` và `Services/`, sau đó chuyển cả XAML/code-behind trong một thay đổi riêng.
- `Models/` chứa cấu trúc dữ liệu; `Services/` chứa logic nghiệp vụ/kỹ thuật. Không đặt thuật toán quét mạng hoặc tính subnet trong view.
- Khi chuyển sang `Views/`, phải kiểm tra `StartupUri` trong `App.xaml`, build items và namespace nếu có.

> Đây là bản đồ thành phần đã biết và cấu trúc mục tiêu được khuyến nghị, không khẳng định là danh sách đầy đủ của repository. Khi tiếp tục, đối chiếu với cây thư mục thực tế và tên class/property; không tự ý đổi đường dẫn hoặc tạo file trùng chức năng.



## 2A. Tiêu chuẩn thiết kế giao diện — áp dụng từ 2026-10-24

### Nguồn quy tắc

- `CODING_STANDARDS.md`: quy tắc cốt lõi phải tuân thủ khi sửa code và XAML, bao gồm design tokens và checklist nghiệm thu UI.
- `wpf_xaml_ui_design_standards.md`: tài liệu tham chiếu đầy đủ cho spacing, typography, kích thước control, bố cục theo tình huống, DataGrid, accessibility và Design System.
- Khi tài liệu có giá trị khuyến nghị khác nhau theo ngữ cảnh, ưu tiên khả năng đọc/thao tác và kiểm thử thực tế; giữ một bộ token nhất quán thay vì áp máy móc mọi giá trị.

### Đã áp dụng vào `MainWindow.xaml` trong gói cập nhật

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
- Bản thiết kế không tự di chuyển file vào `Views/`; vị trí file chỉ thay đổi nếu người phát triển thực hiện riêng và kiểm tra `App.xaml`, project build items và namespace.


## 3. Chức năng hiện có và phần vừa cập nhật

### 3.1. Tính toán subnet

- `NetworkCalculator` được gọi từ `MainWindow.xaml.cs` để tính các thông số subnet.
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

### 3.5. Settings modal và cấu hình người dùng

- `btnSettings` mở `SettingsWindow` dưới dạng modal và đặt `Owner = MainWindow`; khi cửa sổ đang mở, nội dung cửa sổ chính được làm mờ bằng WPF `BlurEffect` radius 4, opacity còn 90% và có lớp tint alpha khoảng 10%.
- `SettingsWindow` giữ tỷ lệ cửa sổ rộng:cao 3:4, mở giữa cửa sổ chủ; kích thước được giới hạn theo vùng làm việc màn hình để giảm nguy cơ bị cắt.
- Sidebar trái dùng tone sáng, có ô tìm kiếm nằm dưới tiêu đề; tìm kiếm lọc các mục Chung, Quét mạng, Giao diện, Dữ liệu & CSV và Giới thiệu.
- Vạch ngăn đứng cao hết vùng sidebar có shadow hướng về bên phải. Nền nội dung bên phải dùng tone sáng dịu `#F1F4F9`; sidebar dùng `#F7F9FC`; các card trắng nổi bật trên nền nội dung.
- Nút Lưu xác thực các giá trị trước khi lưu; Hủy/đóng không áp dụng thay đổi chưa lưu; `Esc` đóng và `Ctrl+S` lưu.
- `Models/AppSettings.cs` và `Services/AppSettingsService.cs` lưu timeout mặc định, concurrency mặc định, mật độ DataGrid và tùy chọn tự mở CSV trong `%LOCALAPPDATA%\NetworkTools\settings.json`.
- Tùy chọn mặc định có hiệu lực trong giao diện khi mở ứng dụng/lưu thiết lập; không cho mở Settings trong lúc scanner đang chạy.
- **Chưa được xác nhận:** cách hiển thị trên Windows thật, thao tác bàn phím, lưu/đọc cấu hình sau khởi động lại và hành vi DPI/scaling vẫn cần kiểm thử trên máy Windows.

### 3.5. Build, run và Git

- **Đã kiểm thử:** Người dùng xác nhận `dotnet build` không có lỗi.
- **Đã kiểm thử:** Người dùng xác nhận `dotnet run` chạy không có lỗi.
- **Đã hoàn tất:** Người dùng xác nhận đã push các thay đổi code lên GitHub.
- **Chưa được xác nhận:** Các tình huống quét thực tế, dừng quét, CIDR/input sai và kết quả ping trên mạng thật chưa được báo cáo là đã kiểm thử thành công. Không đánh dấu các mục này là pass cho đến khi có xác nhận.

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

- [ ] Đối chiếu `MainWindow.xaml`, `MainWindow.xaml.cs`, `NetworkScanner.cs` và các model để xác nhận event handler, chữ ký method và binding.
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
3. Giữ logic kỹ thuật trong `Services`, để `MainWindow.xaml.cs` điều phối giao diện.
4. Dùng `async`/`await`, cancellation và giới hạn concurrency phù hợp; scan dùng ICMP thật, không dùng dữ liệu giả.
5. Thực hiện thay đổi nhỏ, theo từng bước; không viết lại toàn bộ project khi không cần thiết.
6. Chạy `dotnet build`, `dotnet run` và kiểm thử chức năng liên quan.
7. Ghi rõ trong tài liệu điều gì đã triển khai, điều gì đã kiểm thử và điều gì còn pending.
8. Trước commit, kiểm tra `git status`, `git diff` và `git diff --cached`; sau push, xác nhận đúng repository/branch.

## 6. Nhật ký cập nhật

### 2026-10-24

- Kết nối `btnStartScan` và `btnStopScan` với event handler trong `MainWindow.xaml.cs`.
- Gọi service quét mạng từ UI và hiển thị kết quả qua `dgScanResults`.
- Cập nhật trạng thái và tiến độ qua `lblScanStatus` và `prgScanProgress`.
- Người dùng xác nhận `dotnet build` và `dotnet run` đều không có lỗi.
- Người dùng xác nhận đã push thay đổi code lên GitHub.
- Kiểm thử quét thực tế, dừng quét và input không hợp lệ vẫn cần được xác nhận riêng.
- Thêm nút Cài đặt và `SettingsWindow` modal 3:4 với sidebar tìm kiếm, nội dung theo mục chọn, overlay tint 10% và `BlurEffect` trên cửa sổ chủ.
- Thêm lưu cấu hình người dùng cho timeout/concurrency, mật độ DataGrid và tùy chọn tự mở CSV sau khi xuất.
- Kiểm tra tĩnh XAML/XML, tên event handler, tên control và resource references; build/runtime vẫn cần được xác nhận trên Windows.

### Bổ sung 2026-10-24 — Design standards

- Tích hợp tóm tắt UI/UX vào `CODING_STANDARDS.md`; giữ nguyên tài liệu chi tiết `wpf_xaml_ui_design_standards.md` làm nguồn tham chiếu.
- Chuẩn bị `MainWindow.xaml` theo design system và tên control hiện có.
- XML parse và đối chiếu handler/control được thực hiện trong quá trình tạo gói; WPF build/runtime và kiểm tra hiển thị vẫn pending.

### Bổ sung 2026-10-24 — Hoàn thiện scanner và CSV (chưa nghiệm thu runtime)

- Cập nhật `NetworkScanner` sang worker pool có giới hạn để tránh tạo một task trên mỗi địa chỉ; thêm `ConfigureAwait(false)` cho tác vụ mạng trong service.
- Chuẩn hóa kiểm tra timeout/concurrency ở giao diện theo giới hạn service.
- Khi dừng hoặc xảy ra lỗi, khôi phục các kết quả ICMP đã thu nhận được, kể cả khi callback cập nhật UI còn đang chờ.
- Thêm `btnExportCsv` và `CsvExportService` với UTF-8 BOM, header chứa ngữ cảnh cấu hình, escaping CSV và định dạng số không phụ thuộc locale.
- XAML đã được kiểm tra cú pháp XML và đối chiếu handler/control bằng kiểm tra tĩnh. Chưa chạy được `dotnet build`/`dotnet run` trong môi trường tạo file vì không có `dotnet` CLI; cần kiểm thử trên Windows.


### Bổ sung 2026-10-24 — Settings modal

- Thêm nút Cài đặt trong `MainWindow.xaml`.
- Thêm `SettingsWindow.xaml` và code-behind với sidebar tìm kiếm, trang cấu hình, footer Lưu/Hủy, và tỷ lệ cửa sổ 3:4.
- Thêm overlay tint 10% cùng `BlurEffect` radius 4 trên nội dung cửa sổ chính khi hộp thoại mở; khôi phục effect/opacity/visibility trong `finally`.
- Thêm `AppSettings` và `AppSettingsService` để lưu 4 tùy chọn ở LocalAppData.
- Tích hợp settings vào giá trị khởi tạo timeout/concurrency, mật độ DataGrid và tùy chọn tự mở CSV.
- Kiểm tra XML, event handler và StaticResource tĩnh đã thực hiện; WPF build/runtime chưa được xác nhận do môi trường hiện tại không có .NET CLI.
