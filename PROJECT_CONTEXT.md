# PROJECT_CONTEXT: NetworkTools

**Cập nhật gần nhất:** 2026-10-24 — tích hợp tiêu chuẩn thiết kế WPF/XAML  
**Trạng thái hiện tại:** Đã kết nối giao diện quét mạng với service; người dùng xác nhận `dotnet build` và `dotnet run` chạy không lỗi, sau đó đã push thay đổi lên GitHub.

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
├── CODING_STANDARDS.md
├── PROJECT_CONTEXT.md
├── wpf_xaml_ui_design_standards.md
├── Models/                        # Các model dữ liệu trao đổi giữa UI và service
│   ├── SubnetInfo.cs
│   ├── HostScanResult.cs
│   └── ScanProgressInfo.cs
└── Services/                      # Logic tính toán và xử lý mạng
    ├── NetworkCalculator.cs
    └── NetworkScanner.cs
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
- Giữ ba handler `BtnCalculate_Click`, `BtnStartScan_Click`, `BtnStopScan_Click`; không thay đổi Services hoặc Models chỉ để phục vụ hình thức.
- Giữ focus indicator cho điều hướng bàn phím và dùng nhãn trạng thái bằng chữ cùng màu.

### Trạng thái kiểm chứng giao diện

- Đã kiểm tra XAML như XML và đối chiếu tên control/event với code-behind được cung cấp trong gói cập nhật.
- **Chưa được xác nhận:** build WPF thực tế, mở cửa sổ trong Windows, không có binding/resource errors và kiểm thử Display Scaling 100%/125%/150%. Cần chạy `dotnet build` và `dotnet run` trên máy phát triển trước khi coi UI refresh là đã nghiệm thu.
- Bản thiết kế không tự di chuyển file vào `Views/`; vị trí file chỉ thay đổi nếu người phát triển thực hiện riêng và kiểm tra `App.xaml`, project build items và namespace.


## 3. Chức năng đã triển khai

### 3.1. Tính toán subnet

- `NetworkCalculator` được gọi từ `MainWindow.xaml.cs` để tính các thông số subnet.
- Code-behind lấy input từ giao diện, gọi service và hiển thị kết quả; thuật toán tính toán thuộc service, không đặt trong XAML.

### 3.2. Network scanner

- Đã có `NetworkScanner` phục vụ quét địa chỉ mạng bằng ICMP và xử lý đầu vào CIDR theo implementation hiện có.
- Luồng quét được thiết kế theo hướng bất đồng bộ, có giới hạn concurrency, hỗ trợ hủy và báo tiến độ.
- Kết quả và tiến độ được truyền bằng model. Trước khi chỉnh sửa, phải kiểm tra `NetworkScanner.cs` cùng model thực tế để dùng đúng method signature và tên property; không tự đoán API hoặc tạo method trùng.
- Kết quả cần phản ánh ping ICMP thật, không dùng mock data.

### 3.3. Kết nối giao diện với service

Các control hiện có trong cửa sổ quét gồm:

- `btnStartScan`: bắt đầu quét, gắn với `BtnStartScan_Click`.
- `btnStopScan`: yêu cầu dừng quét, gắn với `BtnStopScan_Click`.
- `dgScanResults`: hiển thị danh sách kết quả trả về.
- `lblScanStatus`: hiển thị trạng thái quét.
- `prgScanProgress`: hiển thị tiến độ.
- Các ô nhập CIDR, timeout và concurrency được đọc từ giao diện để truyền cho service.

Code-behind gọi service, kiểm tra dữ liệu đầu vào, quản lý `CancellationTokenSource`, cập nhật trạng thái/tiến độ và hiển thị kết quả. Khi thay đổi luồng này, cần giữ đúng vòng đời cancellation và tránh để callback progress của lượt quét cũ cập nhật UI sau khi lượt quét đã kết thúc.

### 3.4. Build, run và Git

- **Đã kiểm thử:** Người dùng xác nhận `dotnet build` không có lỗi.
- **Đã kiểm thử:** Người dùng xác nhận `dotnet run` chạy không có lỗi.
- **Đã hoàn tất:** Người dùng xác nhận đã push các thay đổi code lên GitHub.
- **Chưa được xác nhận:** Các tình huống quét thực tế, dừng quét, CIDR/input sai và kết quả ping trên mạng thật chưa được báo cáo là đã kiểm thử thành công. Không đánh dấu các mục này là pass cho đến khi có xác nhận.

## 4. Việc còn cần làm / kiểm thử tiếp theo

### Ưu tiên 1 — Kiểm thử chức năng quét

- [ ] Quét một CIDR nhỏ trong mạng được phép kiểm thử; xác nhận danh sách IP và kết quả hiển thị đúng.
- [ ] Kiểm tra các cột trong `dgScanResults` khớp với binding/model hiện tại (IP, trạng thái, thời gian phản hồi và chi tiết nếu có).
- [ ] Kiểm tra `prgScanProgress` và `lblScanStatus` trong khi quét, khi hoàn tất và khi bị hủy.
- [ ] Nhấn Stop khi quét đang chạy; xác nhận tác vụ kết thúc có kiểm soát và trạng thái/nút giao diện trở về đúng.
- [ ] Thử CIDR sai, input bỏ trống, timeout/concurrency không hợp lệ; xác nhận có thông báo phù hợp và ứng dụng không crash.
- [ ] Kiểm tra host không trả lời ICMP. Ping thất bại không chứng minh chắc chắn thiết bị không tồn tại vì firewall hoặc chính sách mạng có thể chặn ICMP.
- [ ] Kiểm tra callback progress cũ không ghi đè kết quả của lượt quét mới.

### Ưu tiên 2 — Rà soát và hoàn thiện

- [ ] Đối chiếu `MainWindow.xaml`, `MainWindow.xaml.cs`, `NetworkScanner.cs` và các model để xác nhận event handler, chữ ký method và binding.
- [ ] Kiểm tra CIDR lớn, timeout và concurrency theo giới hạn đang được service áp dụng.
- [ ] Kiểm tra `.gitignore` có loại `bin/`, `obj/` và file cục bộ/secret thích hợp.
- [ ] Sau khi cập nhật hai tài liệu trong repository, chạy lại `git diff`, `dotnet build`, rồi commit/push tài liệu.

### Backlog chưa xác nhận đã triển khai

- Chưa có xác nhận về hỗ trợ IPv6.
- Chưa có xác nhận về xuất kết quả scan ra CSV/JSON, lịch sử scan hoặc logging.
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

### Bổ sung 2026-10-24 — Design standards

- Tích hợp tóm tắt UI/UX vào `CODING_STANDARDS.md`; giữ nguyên tài liệu chi tiết `wpf_xaml_ui_design_standards.md` làm nguồn tham chiếu.
- Chuẩn bị `MainWindow.xaml` theo design system và tên control hiện có.
- XML parse và đối chiếu handler/control được thực hiện trong quá trình tạo gói; WPF build/runtime và kiểm tra hiển thị vẫn pending.
