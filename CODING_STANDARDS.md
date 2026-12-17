# QUY TẮC ĐẶT TÊN VÀ GHI CHÚ CODE (CODING STANDARDS)

**Dự án:** NetworkTools (.NET WPF / C#)  
**Cập nhật:** 2026-10-30 (bổ sung quy tắc quản lý hạ tầng, trạng thái dựa trên evidence và vòng đời hiệu năng trang)

Tài liệu này quy định cách viết code và các nguyên tắc cần giữ khi tiếp tục phát triển NetworkTools. Khi sửa code hiện có, ưu tiên giữ nguyên kiến trúc và hành vi đã hoạt động; chỉ thay đổi phần liên quan trực tiếp đến yêu cầu.

---

## I. QUY TẮC ĐẶT TÊN (NAMING CONVENTIONS)

### 1. Thư mục và file

- **Thư mục:** dùng `PascalCase`, tên số nhiều thể hiện vai trò, ví dụ `Views`, `Models`, `Services`, `Helpers`.
- **File C# (`.cs`):** dùng `PascalCase`; tên file khớp với class/interface chính, ví dụ `NetworkCalculator.cs`, `NetworkScanner.cs`.
- **File XAML (`.xaml`):** dùng `PascalCase`, ví dụ `Views/MainWindow.xaml`.

### 2. Class, interface, enum

- **Class/Struct:** dùng `PascalCase`, ví dụ `NetworkCalculator`, `NetworkScanner`, `HostScanResult`.
- **Interface:** bắt đầu bằng `I` + `PascalCase`, ví dụ `INetworkService`.
- **Enum:** tên enum và các giá trị dùng `PascalCase`.

### 3. Biến và hằng số

- **Biến cục bộ/tham số:** dùng `camelCase`, ví dụ `ipAddress`, `subnetMask`, `cidrValue`.
- **Private fields:** dùng `_camelCase`, ví dụ `_networkCalculator`, `_networkScanner`, `_scanCancellationTokenSource`.
- **Hằng số:** theo quy ước hiện tại của dự án dùng `ALL_CAPS` và dấu gạch dưới, ví dụ `MAX_CIDR`. Không đổi tên hằng số hiện có nếu không liên quan trực tiếp đến task.

### 4. Hàm và event handler

- **Method:** dùng `PascalCase`, tên bắt đầu bằng động từ mô tả hành động, ví dụ `CalculateSubnet()`, `ScanNetworkAsync()`.
- **WPF event handler:** theo mẫu `ControlName_EventName`, ví dụ `BtnCalculate_Click`, `BtnStartScan_Click`, `BtnStopScan_Click`.
- Tên event handler trong XAML phải khớp chính xác với method trong code-behind.

### 5. Đặt tên control XAML

Mọi control cần có `x:Name` với tiền tố loại control và tên mục đích.

| Loại control | Tiền tố | Ví dụ |
|---|---|---|
| TextBox | `txt` | `txtIpAddress`, `txtScanCidr`, `txtTimeoutMs`, `txtConcurrency` |
| Button | `btn` | `btnCalculate`, `btnStartScan`, `btnStopScan` |
| TextBlock/Label | `lbl` | `lblTitle`, `lblScanStatus` |
| ComboBox | `cbo` | `cboSubnetMask` |
| CheckBox | `chk` | `chkEnableLogging` |
| DataGrid/ListView | `dg` / `lst` | `dgScanResults`, `lstHistory` |
| Grid/StackPanel | `grd` / `pnl` | `grdMainLayout`, `pnlInput` |
| ProgressBar | `prg` | `prgScanProgress` |

---

## II. QUY TẮC KIẾN TRÚC VÀ PHÂN TÁCH TRÁCH NHIỆM

1. **XAML chỉ mô tả giao diện.** Không đặt thuật toán quét mạng hoặc tính toán subnet trong XAML.
2. **Code-behind (`Views/MainWindow.xaml.cs`) điều phối giao diện.** Đọc input, gọi service, nhận tiến độ/kết quả và cập nhật control.
3. **Services chứa logic nghiệp vụ/kỹ thuật.** `NetworkCalculator` xử lý tính toán subnet; `NetworkScanner` chịu trách nhiệm quét ICMP và phân tích CIDR theo implementation hiện có.
4. **Models biểu diễn dữ liệu.** Kết quả scan và dữ liệu tiến độ nên dùng model rõ ràng, không dùng chuỗi UI làm cấu trúc dữ liệu nội bộ.
5. Không tạo service/model trùng lặp nếu dự án đã có thành phần đáp ứng yêu cầu. Trước khi sửa, đọc file hiện tại và tái sử dụng cấu trúc có sẵn.
6. Không tự ý viết lại toàn bộ cửa sổ hoặc thay đổi layout/đặt tên control không liên quan đến task.

---

## III. QUY TẮC XỬ LÝ BẤT ĐỒNG BỘ VÀ QUÉT MẠNG

- Dùng `async`/`await` cho tác vụ quét để không chặn UI thread.
- Dùng `CancellationToken` để hỗ trợ dừng quét; nút Stop phải yêu cầu hủy tác vụ hiện tại, không khởi động lượt quét thứ hai.
- Giới hạn mức chạy đồng thời bằng worker pool có số lượng cố định hoặc `SemaphoreSlim`; không tạo một `Task` cho mọi host nếu có thể dùng nhóm worker hữu hạn.
- Không dùng dữ liệu giả/mock cho kết quả ping. Kết quả phải đến từ ICMP ping thật.
- Truyền tiến độ qua `IProgress<T>` hoặc cơ chế tương đương. Callback có thể chạy trên worker thread; mọi thao tác với control/`ObservableCollection` phải được đưa về UI Dispatcher. Nếu cần giữ kết quả khi hủy, phải ghi nhận kết quả đồng bộ, độc lập với callback UI đang chờ.
- Khi cập nhật `ObservableCollection` hoặc control WPF, bảo đảm thao tác diễn ra trên UI thread.
- Xử lý input không hợp lệ và ngoại lệ dự kiến bằng thông báo phù hợp; không để input lỗi làm crash ứng dụng.
- Dọn dẹp `CancellationTokenSource` đúng vòng đời, tránh giữ tham chiếu cũ hoặc cập nhật UI từ lượt quét đã kết thúc.
- Ping không phản hồi không đồng nghĩa chắc chắn thiết bị không tồn tại; firewall/chính sách mạng có thể chặn ICMP. Trạng thái hiển thị phải phản ánh đúng dữ liệu service trả về.
- Trước khi gọi hoặc thay đổi API của `NetworkScanner`, đọc chữ ký method trong source thực tế; không dựa vào signature đoán từ tài liệu hoặc câu trả lời trước đó.

---

## IV. QUY TẮC GHI CHÚ CODE (COMMENTING RULES)

Ghi chú giải thích **tại sao** và **logic xử lý như thế nào**, không lặp lại điều code đã thể hiện rõ.

### 1. Chia cụm lệnh

Trong hàm có logic dài/phức tạp, chia thành các cụm và ghi chú ngắn bằng tiếng Việt.

```csharp
private void CalculateSubnetLogic()
{
    // Cụm 1: Kiểm tra và làm sạch dữ liệu đầu vào
    string input = txtInput.Text.Trim();

    // Cụm 2: Gọi service tính toán subnet
    var result = _networkCalculator.CalculateSubnet(input, cidr);

    // Cụm 3: Hiển thị kết quả lên giao diện
    txtResult.Text = result.NetworkAddress;
}
```

### 2. XML Documentation Comments

Với class/interface/method công khai, dùng `///` để mô tả chức năng, tham số (`<param>`) và giá trị trả về (`<returns>`) khi phù hợp.

```csharp
/// <summary>
/// Tính các thông số subnet từ địa chỉ IPv4 và CIDR.
/// </summary>
/// <param name="ipAddress">Địa chỉ IPv4 đầu vào.</param>
/// <param name="cidr">Độ dài prefix CIDR.</param>
/// <returns>Đối tượng chứa thông tin subnet.</returns>
public SubnetInfo CalculateSubnet(string ipAddress, int cidr)
{
    // Logic xử lý...
}
```

### 3. TODO / FIXME

- `// TODO:` đánh dấu công việc chưa hoàn thành hoặc cần bổ sung.
- `// FIXME:` đánh dấu lỗi đã biết hoặc đoạn xử lý tạm cần sửa.
- Khi hoàn tất TODO, cập nhật/xóa ghi chú để tài liệu không gây hiểu nhầm.

---

## V. QUY TẮC DATA BINDING VÀ HIỂN THỊ KẾT QUẢ

- Gán nguồn dữ liệu cho `DataGrid` từ collection/model phù hợp; tránh tự tạo từng dòng UI nếu có thể bind dữ liệu.
- Giữ nhất quán giữa tên property của model và `Binding` trong XAML.
- Cập nhật trạng thái quét, tiến độ và số lượng kết quả để phân biệt đang chạy, hoàn tất, bị hủy hoặc gặp lỗi.
- Nếu service phát tiến độ từng host, tránh để callback cũ của lượt quét trước ghi đè UI.
- Khi kết thúc quét, đồng bộ lại danh sách theo kết quả cuối cùng của service; khi bị hủy/lỗi, giữ lại toàn bộ kết quả đã nhận được, không phụ thuộc callback UI còn nằm trong hàng đợi.


## QUY TẮC XUẤT CSV

- Dùng service riêng cho việc serialize/xuất file; code-behind chỉ mở hộp thoại lưu file, truyền dữ liệu và thông báo thành công/thất bại.
- Escape theo quy tắc CSV: trường có dấu phẩy, dấu nháy kép hoặc xuống dòng phải được bao bằng dấu nháy kép; dấu nháy kép bên trong phải được nhân đôi.
- Xuất UTF-8 có BOM khi cần tương thích mở trực tiếp bằng Excel và giữ tiếng Việt có dấu. Dùng `CultureInfo.InvariantCulture` cho giá trị số trong file để dữ liệu không đổi theo locale máy.
- CSV cần có header và đủ ngữ cảnh để biết kết quả thuộc lượt quét nào (CIDR, timeout, concurrency). Không xuất dữ liệu giả.
- Không bật chức năng xuất khi chưa có kết quả; nếu lượt quét bị hủy, cho phép xuất các kết quả thực sự đã thu thập được và thể hiện rõ trạng thái dừng trên UI.

---

## VI. KIỂM TRA TRƯỚC KHI COMMIT

1. Chạy `dotnet build` và xử lý hết lỗi build.
2. Chạy `dotnet run` để xác nhận ứng dụng khởi động được.
3. Với thay đổi chức năng, kiểm thử thủ công đường đi chính và các trường hợp lỗi liên quan.
4. Chạy `git status` và `git diff`; không commit `bin/`, `obj/`, secret, token hoặc cấu hình máy cá nhân.
5. Stage có chọn lọc và kiểm tra `git diff --cached` trước khi commit.
6. Sau push, xác nhận commit xuất hiện trên đúng repository/branch.
7. Cập nhật `PROJECT_CONTEXT.md` để phân biệt rõ phần đã triển khai, đã kiểm thử và còn pending.

### Trạng thái tại 2026-10-24

Người dùng xác nhận thay đổi kết nối nút quét và hiển thị kết quả đã vượt qua `dotnet build` và `dotnet run`, sau đó đã push lên GitHub. Kiểm thử scan trên mạng thật, thao tác Stop và input sai vẫn cần được xác nhận riêng; không ghi là đã pass khi chưa kiểm thử.

---

## VII. TIÊU CHUẨN THIẾT KẾ GIAO DIỆN WPF/XAML

Tài liệu tham chiếu đầy đủ: [`wpf_xaml_ui_design_standards.md`](wpf_xaml_ui_design_standards.md). Phần dưới đây là quy tắc cốt lõi bắt buộc áp dụng khi tạo hoặc sửa giao diện; không sao chép toàn bộ tài liệu tham chiếu để tránh hai bộ quy tắc bị lệch nhau.

### 1. Design system và nguyên tắc

- Dùng `Segoe UI` cho UI; chỉ dùng `Consolas` cho khối dữ liệu kỹ thuật/log cần căn ký tự.
- Ưu tiên `Grid` với `Auto` và `*` cho bố cục; dùng `MinWidth`/`MinHeight` có chủ đích và kiểm thử cửa sổ không tối đa hóa.
- Tách cấu trúc, màu, typography và style; dùng `Window.Resources` hoặc `ResourceDictionary` cho các style/token dùng lại. Chỉ tách nhiều dictionary khi quy mô thực sự cần.
- Dùng màu theo vai trò (`Background`, `Surface`, `TextPrimary`, `TextSecondary`, `Border`, `Accent`, `Success`, `Warning`, `Error`, `Focus`), không rải mã màu rời rạc nếu màu được dùng lặp lại.
- Không đổi tên `x:Name`, event handler hoặc binding hiện có chỉ vì chỉnh sửa hình thức. Không đưa logic nghiệp vụ vào XAML.

### 2. Design tokens mặc định

| Hạng mục | Chuẩn khởi điểm |
|---|---|
| Thang spacing | 4, 8, 12, 16, 24, 32 DIP; dùng nhất quán |
| Padding cửa sổ / nội dung | 24 DIP |
| Padding card / panel | 16–24 DIP |
| Khoảng cách field | 12–16 DIP |
| Label đến input | 6–8 DIP |
| Khoảng cách section | 24–32 DIP |
| Font UI body | 14 |
| Font metadata | 12; không dùng cho thông tin quan trọng |
| Tiêu đề section | 18, SemiBold |
| Tiêu đề trang | 24–28, SemiBold |
| Button / TextBox | thường 36–40 DIP; cần đồng bộ theo hàng |
| DataGrid row | thường 34–38 DIP |
| DataGrid cell padding | ngang 8–12, dọc 6–8 DIP |
| Border radius | input/button 4–8; card 10–12 |
| Display Scaling để kiểm thử | 100%, 125%, 150% |

Các số liệu trên là baseline, không phải kích thước cứng cho mọi màn hình. Không ưu tiên nhét thêm thông tin bằng cách thu nhỏ chữ hoặc vùng tương tác.

### 3. Quy tắc form, trạng thái và DataGrid

- Label phải rõ ràng và không được thay thế chỉ bằng placeholder; đặt label trên input khi phù hợp.
- Form chỉ để các trường liên quan cùng hàng nếu vẫn đủ rộng; vùng nội dung phải có thể co giãn.
- Trạng thái cần có chữ/nhãn đi cùng màu sắc; không biểu đạt Online/Offline/Error chỉ bằng màu.
- DataGrid cần header đủ tương phản, cột có ý nghĩa, chọn dòng và điều hướng bàn phím; bật virtualization khi phù hợp.
- Chỉ cắt nội dung dài có chủ đích; cung cấp `ToolTip` hoặc cách xem đầy đủ. Không lồng `ScrollViewer` ngoài DataGrid nếu làm ảnh hưởng cơ chế cuộn/virtualization.
- Với cửa sổ nhỏ hoặc nội dung tiếng Việt dài, kiểm tra chồng lấn, clipping và khả năng thao tác; không đặt `Height` cố định cho vùng text có thể thay đổi độ dài.

### 4. Accessibility và focus

- Không đặt `FocusVisualStyle="{x:Null}"` nếu chưa thay thế bằng focus indicator dễ thấy.
- Control phải có focus/hover/pressed/disabled state phù hợp; giữ thứ tự Tab hợp lý và kiểm thử thao tác bằng bàn phím.
- Nút chỉ có icon cần `AutomationProperties.Name`. Tooltip không thay thế nhãn hoặc hướng dẫn thiết yếu.
- Ưu tiên tương phản tốt và không dùng màu làm tín hiệu duy nhất.

### 5. Nghiệm thu thay đổi XAML

- [ ] Tên control, event handler, binding và resource key không bị mất hoặc sai.
- [ ] XML/XAML parse được và `dotnet build` thành công trên Windows với target framework của project.
- [ ] Ứng dụng chạy được; không có binding/resource error mới.
- [ ] Kiểm tra thao tác chuột và bàn phím, focus state, text tiếng Việt, dữ liệu dài và DataGrid cuộn/chọn dòng.
- [ ] Kiểm tra cửa sổ không tối đa hóa, cửa sổ tối đa hóa và scaling 100%, 125%, 150%.
- [ ] Cập nhật `PROJECT_CONTEXT.md`, ghi rõ phần đã kiểm tra và phần còn pending.



---

## VIII. TIÊU CHUẨN SETTINGS WINDOW / MODAL BACKDROP

- `SettingsWindow` là cửa sổ modal độc lập, mở bằng `Owner = MainWindow`; không giả lập dialog dài bằng `Popup` menu.
- Bố cục Settings duy trì tỷ lệ khung 3:4; khi tính kích thước, phải giới hạn theo vùng làm việc màn hình để cửa sổ không bị cắt. Kiểm tra DPI và màn hình phụ nếu có.
- Sidebar có tiêu đề trước ô tìm kiếm; tìm kiếm lọc mục điều hướng. Khu vực nội dung phải thể hiện tiêu đề tương ứng với mục đang chọn.
- Vạch chia sidebar dùng độ tương phản và bóng nhẹ có kiểm soát; tránh shadow đậm hoặc đường phân cách quá nặng.
- Khi mở Settings, chỉ làm mờ vùng nội dung cửa sổ chủ, thêm tint alpha khoảng 10%, và khôi phục `Effect`, `Opacity`, overlay trong `finally` kể cả khi người dùng đóng dialog hoặc có exception.
- Phân biệt WPF `BlurEffect` với Windows Acrylic/Mica: không gọi hiệu ứng này là blur nền desktop/OS hoặc khúc xạ Liquid Glass thật.
- Tất cả điều khiển có hành vi phải hoạt động: điều hướng, tìm kiếm, Lưu, Hủy, Đóng, khôi phục mặc định. Trường số phải được xác thực trước khi ghi settings.
- Lưu cấu hình người dùng vào `%LOCALAPPDATA%` bằng một service riêng; nếu file cấu hình không đọc được, dùng mặc định để ứng dụng vẫn khởi động. Lỗi lưu cần được thông báo thay vì báo thành công.
- Khi tác vụ scanner đang chạy, không mở Settings để tránh thay đổi giá trị mặc định/bảng giữa phiên quét.
- [ ] Test ratio 3:4, căn giữa và không bị clipping ở kích thước màn hình nhỏ.
- [ ] Test tìm kiếm menu, điều hướng bàn phím, `Esc`, `Ctrl+S`, Lưu/Hủy.
- [ ] Test các giá trị timeout/concurrency biên và file settings bị thiếu/hỏng/không có quyền.
- [ ] Test overlay blur/tint khi mở và đóng Settings; xác nhận giao diện trở lại bình thường sau mọi đường đi.


## TCP Port Tester standards
- Network connection attempts must be asynchronous and cancellable; never block the WPF UI thread.
- Limit concurrency and number of requested ports; validate each port to `1..65535`.
- Distinguish explicit connection refusal (`Closed`) from timeout (`Timeout`); never infer that a timeout proves a port is closed.
- Dispose `TcpClient`, cancellation sources and semaphores; preserve completed results if a run is cancelled.
- CSV output uses UTF-8 BOM and a shared escaping function.


##  Liquid Glass Context Menu

- Dùng `Popup` WPF riêng thay vì `ContextMenu` mặc định khi cần bố cục và bề mặt kính tùy chỉnh.
- Đặt popup theo vị trí con trỏ; menu phải có nền bán trong suốt, gradient/viền sáng tinh tế, góc bo và bóng mềm; giữ tương phản chữ đủ rõ.
- Khi popup mở, chỉ blur/tint nội dung cửa sổ chủ; popup vẫn sắc nét. Luôn lưu và khôi phục `Effect`, `Opacity` và trạng thái overlay để không làm thay đổi giao diện sau khi đóng.
- Menu phải đóng bằng Esc/nhấn ngoài; lệnh không hợp lệ ở trạng thái hiện tại phải bị disable và handler cần kiểm tra trạng thái lần nữa.
- Không chặn menu chỉnh sửa mặc định của `TextBox`/`PasswordBox`; xử lý chuột phải ở vùng làm việc/DataGrid nhưng giữ Cut/Copy/Paste trong ô nhập.
- Menu gọi lại handler/service hiện có, không nhân đôi thuật toán ở code-behind. Mọi nút menu phải có tác dụng thật.
- Lưu ý: đây là hiệu ứng kính mờ trong nội dung WPF của ứng dụng, không phải Acrylic/Mica hoặc blur toàn desktop do hệ điều hành cung cấp.

## VII. LAN Device Discovery Pro (2026-10-26)

- Giữ `NetworkScanner` là service ICMP; logic nhận diện bổ sung nằm trong `DeviceDiscoveryService` và dữ liệu nằm trong `DeviceDiscoveryResult`/`DeviceDiscoveryProgressInfo`.
- `HostScanResult.IsAlive`/`Status`/`RoundtripTimeMs` luôn phản ánh Ping; không đổi host thành ICMP Online chỉ vì TCP port mở.
- TCP port mở phải được xác nhận bằng `TcpClient.ConnectAsync` thành công, tái sử dụng `TcpPortTesterService`; không suy đoán từ Ping hoặc ARP.
- Đọc MAC qua Windows IP Helper API, không thực thi lệnh ARP theo ngôn ngữ hệ thống và không tự động kết luận MAC cho subnet được định tuyến.
- OUI vendor lookup dùng registry IEEE cục bộ; không gửi MAC tới dịch vụ lookup bên ngoài. Tệp cache nằm trong `%LOCALAPPDATA%\NetworkTools\oui.csv`.
- Giới hạn 64 port/lượt, giới hạn connection concurrency và dùng `CancellationToken` cho thao tác TCP. Dò các host không phản hồi Ping phải là lựa chọn tường minh.
- Mọi cập nhật ObservableCollection/DataGrid phải chạy trên UI Dispatcher. Kết quả đã thu thập cần được lưu độc lập với callback UI để bảo toàn dữ liệu khi Stop.

## Device inventory feature
- Persist the device inventory under `%LOCALAPPDATA%\NetworkTools\device-inventory.json`; do not store invented inventory rows.
- Keep scan observations and curated inventory as separate navigation views. A scan can update observed fields (IP, hostname, MAC, manufacturer, open ports, status, last seen), but must not overwrite user-maintained `DeviceType`, `Notes`, or `FirstSeen`.
- Supported device categories include Computer, Industrial PC, Printer, Switch, Wi-Fi Router, Access Point, Firewall, Core Switch, Laptop, Phone, Camera, Server, Other, and Unclassified (localized in UI).
- Counts are calculated from inventory records. CSV exports must escape fields and include device classification and observation timestamps.



## Quy tắc MainWindow Sidebar Navigation

- Khi người dùng yêu cầu sidebar A/B, A là nhóm điều hướng tổng bên trái và B là vùng nội dung hiển thị thay đổi theo lựa chọn.
- Những mục như `Danh sách scan` và `Thông tin thiết bị` là các page riêng trong một vùng host của MainWindow (UserControl/page); không mở cửa sổ mới chỉ để đổi mục trừ khi được yêu cầu.
- Tách mục điều hướng nội dung khỏi nhóm hành động/công cụ như TCP Port Tester hoặc Settings.
- Dùng một source of truth cho trạng thái trang được chọn; trạng thái active phải nhìn thấy được, truy cập bằng bàn phím và không chỉ biểu đạt bằng màu.
- Giữ dữ liệu kết quả/quá trình quét khi chuyển trang; việc đổi page không tự ý dừng hoặc khởi chạy lại scanner.


### WPF responsiveness and large lists

- Điều hướng giữa các trang chỉ cập nhật trạng thái giao diện; không đọc/ghi file, hợp nhất collection lớn hoặc thực hiện I/O đồng bộ trong click handler điều hướng.
- Với danh mục dài, ưu tiên `ListBox`/`ListView` có `VirtualizingStackPanel`, `ScrollViewer.CanContentScroll=True` và `VirtualizationMode=Recycling`; tránh bọc `ItemsControl` không ảo hóa trong một `ScrollViewer` bên ngoài.
- Tránh thuật toán O(n²) khi hợp nhất dữ liệu theo khóa. Tạo `Dictionary`/`HashSet` một lần để tra cứu gần O(1) trung bình.
- Khi lưu danh mục lớn, tạo snapshot độc lập trên UI thread rồi serialize/ghi file bằng `Task.Run` hoặc API async; không đọc collection UI trực tiếp từ thread nền.
- Chỉ đồng bộ kết quả scan vào inventory khi scan hoàn tất hoặc dừng, không lặp lại thao tác hợp nhất mỗi lần người dùng chuyển trang.
- Không tuyên bố đã đạt benchmark hiệu năng nếu chưa đo trên máy Windows thực tế; kiểm tra bằng danh mục nhỏ, vài trăm và vài nghìn bản ghi.


## Infrastructure Management — dữ liệu tài sản và trạng thái mạng

- `InfrastructureManagementView` là `UserControl` trong `MainPageHost`; không mở cửa sổ mới khi chuyển mục `Quản lý hạ tầng`.
- Dùng chung `DeviceInventoryService` và `device-inventory.json`; không tạo kho thiết bị thứ hai song song. Các page phải reload từ storage khi được điều hướng tới nếu page khác có thể đã lưu thay đổi.
- `InventoryDevice` lưu định danh/metadata quản lý (`DeviceType`, `Location`, `Notes`) riêng với bằng chứng quan sát (`LastProbeAt`, `LastProbeMethod`, `LastProbeSummary`, `LastStatusReason`, `NetworkCidr`). Scan không được ghi đè loại thiết bị, vị trí hoặc ghi chú người dùng.
- Khi merge kết quả, dùng `Dictionary` theo IP, không tìm tuyến tính lặp lại. Cập nhật `LastSeen` chỉ khi ICMP Echo Reply hoặc TCP handshake mở xác nhận; TCP refused/RST không đủ xác minh trực tiếp máy đích; phép kiểm tra lỗi không được gán thiết bị offline.
- Quy tắc status: phân biệt `ICMP phản hồi`, `TCP có dịch vụ mở`, `TCP chủ động từ chối`, `Không phản hồi`, `Chưa xác minh` và `Dữ liệu cũ`. TCP refused/RST chỉ ghi nhận endpoint hoặc firewall/proxy có gửi phản hồi, không xác minh chắc chắn máy đích và không được cộng vào số thiết bị có xác nhận; thống kê refused riêng. `Không phản hồi` không đồng nghĩa chắc chắn thiết bị đã tắt. Luôn lưu/display thời điểm, phương pháp và lý do.
- Chỉ báo cáo số dải mạng từ `NetworkCidr` đã quan sát/khai báo; thiết bị không có CIDR phải nằm trong nhóm `Chưa gán dải mạng`. Không suy ra VLAN, gateway, subnet mask hoặc số lượng subnet vật lý từ IP đơn lẻ. Tổng record theo IP chưa phải tổng chassis/thiết bị vật lý duy nhất; cần asset ID/serial/verified MAC để xử lý thiết bị nhiều NIC/IP hoặc IP conflict.
- Bảng thiết bị phải dùng DataGrid virtualization. Sơ đồ nhóm theo CIDR phải giới hạn node hiển thị để không tạo hàng nghìn visual controls; bảng là nguồn hiển thị đầy đủ.
- Sơ đồ 2D/isometric hiện chỉ biểu diễn nhóm logic theo CIDR. Không vẽ đường nối switch/port như kết nối vật lý đã xác minh nếu chưa có SNMP/LLDP/CDP evidence.
- Các thông tin loại thiết bị hiện do người dùng phân loại thủ công; không dùng OUI/hostname để khẳng định chắc chắn loại phần cứng.
- File JSON được truy cập qua service. Nếu nhiều view/service instance cùng đọc/ghi, cần đồng bộ trong tiến trình; snapshot độc lập trước khi serialize trên worker thread. Không truy cập ObservableCollection của UI trực tiếp trên thread nền.
- CSV báo cáo phải chứa status hiện hành, lý do/bằng chứng, phương pháp, thời điểm probe, CIDR, loại, vị trí và ghi chú; escape field và dùng UTF-8 BOM.


## X. QUY TẮC QUẢN LÝ HẠ TẦNG VÀ TÍNH CHÍNH XÁC TRẠNG THÁI

- `InfrastructureManagementView` là page/UserControl được host trong MainWindow; không tạo thêm Window riêng cho mục điều hướng này.
- Bảng là nguồn dữ liệu đầy đủ; bật DataGrid row/column virtualization. Sơ đồ 2D/isometric chỉ hiển thị số node giới hạn (80/CIDR, 300 tổng) và phải thông báo rõ phần còn lại vẫn có trong bảng.
- Báo cáo theo CIDR phải dựa trên `NetworkCidr` được ghi nhận từ scan hoặc nhập thủ công; không suy diễn toàn bộ subnet/VLAN của môi trường.
- Trạng thái bắt buộc lưu `LastProbeAt`, `LastProbeMethod`, `LastProbeSummary` và `LastStatusReason`. ICMP Echo Reply hoặc TCP handshake thành công là bằng chứng dịch vụ/host có phản hồi; TCP Connection refused/RST được thống kê riêng vì có thể do firewall/proxy trung gian trả lời; timeout/không có response không chứng minh thiết bị đã tắt. Lỗi probe phải là `Chưa xác minh`. Sau ngưỡng freshness 15 phút, hiển thị `Dữ liệu cũ`.
- Không tự động khẳng định loại thiết bị từ OUI/hostname. Phân loại hiện do kỹ thuật viên lựa chọn; OUI là hãng NIC/đầu MAC, không đồng nghĩa loại thiết bị.
- Tổng hiện tại là số record theo IP. Không báo cáo là số thiết bị vật lý độc nhất khi chưa có asset ID/serial hoặc MAC đã xác minh; phải nêu rủi ro nhiều NIC/IP và IP conflict.
- Sơ đồ theo CIDR chỉ là logical grouping. Không vẽ hoặc tuyên bố switch-port/uplink/neighbor đã xác minh nếu chưa có dữ liệu SNMP/LLDP/CDP.
- Đọc/ghi inventory bằng `DeviceInventoryService`; không serialize trực tiếp ObservableCollection của UI trên worker. Tạo snapshot độc lập trước khi `Task.Run` save. Đồng bộ file giữa các instance service trong cùng tiến trình.
- Bộ cập nhật freshness chỉ chạy khi `InfrastructureManagementView` đang visible; dừng timer khi chuyển sang trang khác để tránh xử lý nền không cần thiết.
- Khi chuyển trang, không đọc/ghi toàn bộ inventory đồng bộ trên UI thread. Giữ nguyên trạng thái và dữ liệu page; không tạo lại view không cần thiết.
- Khi một thiết bị chưa từng có phản hồi, không hiển thị `DateTime.MinValue` như thời điểm thật; UI/CSV phải trình bày rõ chưa từng nhận phản hồi.

- Khi phân loại phản hồi TCP, phải tách `Open` khỏi `Closed` (Connection refused/RST). `Open` là kết nối TCP thành công; `Closed`/RST chỉ cho biết endpoint hoặc firewall có gửi phản hồi từ chối, không đủ để khẳng định máy đích đang hoạt động. `Timeout` không phải `Closed`; lỗi mạng/DNS khi không có phản hồi tích cực phải là chưa xác minh.

- `InventoryDevice.TcpRefusedPortCount` là nullable: null khi lần probe gần nhất không chạy TCP; 0 khi TCP đã quét nhưng không có Connection refused/RST; giá trị dương là số port bị từ chối. Dashboard đếm số thiết bị có ít nhất một RST, tách khỏi KPI có xác nhận ICMP/TCP-open.


## XI. BỘ LỌC DANH SÁCH VÀ PING LẠI NHÓM IP

### Bộ lọc danh sách
- Mỗi danh sách nghiệp vụ cần bộ lọc phù hợp với dữ liệu của nó: text search, loại, trạng thái hoặc trường chuyên biệt; không thêm một ComboBox dư thừa nếu text search đã đáp ứng đúng tác vụ.
- Dùng `ICollectionView.Filter` hoặc cơ chế view tương đương để lọc dữ liệu mà không xóa bản ghi khỏi collection gốc hay file JSON. Bộ đếm phải phân biệt số dòng đang hiển thị và tổng số dòng.
- Filter so sánh text không phân biệt hoa/thường (`StringComparison.OrdinalIgnoreCase`) và phải kiểm tra null/chuỗi rỗng. Search cần bao phủ những trường người dùng cần tra cứu; bộ lọc trạng thái/loại phải có tùy chọn `Tất cả`.
- Thay đổi bộ lọc chỉ thay đổi view; không được ghi/xóa dữ liệu, reset trạng thái probe hoặc thay đổi dữ liệu lưu trữ. Nếu dùng virtualization, không bọc danh sách virtualized trong ScrollViewer ngoài làm mất virtualization.

### Chọn một hoặc nhiều địa chỉ IP
- DataGrid danh sách IP dùng `SelectionMode=Extended` và `SelectionUnit=FullRow`; ListBox thẻ thiết bị dùng `SelectionMode=Extended`. Giao diện cần chỉ dẫn Ctrl/Shift và làm nổi bật rõ trạng thái selected.
- Một selection hiện tại chính là một nhóm Ping tạm thời: một mục được chọn tương ứng một IP; nhiều mục được chọn tương ứng nhiều IP. Không tạo group lưu bền vững nếu người dùng chưa yêu cầu.
- Nút Ping lại chỉ nhận IP từ `SelectedItems`, không lấy toàn bộ collection đã lọc hoặc toàn bộ CIDR. Phải deduplicate, validate IPv4 và từ chối nhóm vượt giới hạn trước khi chạy.
- Dùng `Services/SelectedIpPingService.cs` cho ICMP thật; service có worker pool hữu hạn, cancellation, progress và giới hạn process-wide 64 Ping slot. Giới hạn tối đa 4.096 IP/lượt; giao diện cần xác nhận khi chọn trên 128 IP.
- Khi người dùng Stop, giữ lại kết quả đã hoàn tất; IP chưa chạy hoặc phép thử bị hủy giữa chừng không được ghi thành offline/timeout giả. Chỉ cập nhật các dòng có kết quả thật.
- Khi áp dụng kết quả Ping lại lên bản ghi đã có DNS/MAC/OUI/TCP discovery, chỉ cập nhật trường ICMP/trạng thái/RTT/bằng chứng; phải giữ hostname, MAC, manufacturer, open ports và bộ đếm TCP. Không ghi đè discovery data bằng `HostScanResult` đơn lẻ có các trường TCP mặc định.
- `Timed out`/`No reply` là không nhận ICMP Echo Reply trong timeout, không chứng minh thiết bị đã tắt. `Error` là phép kiểm tra lỗi/chưa xác minh. Không dùng hai trạng thái này làm kết luận offline tuyệt đối.
- Các trang khác nhau có thể tạo view/service instance riêng; service phải có giới hạn concurrency chung phù hợp để không cộng dồn vô hạn khi đổi trang. Các thao tác ghi inventory phải dùng snapshot và service lưu trữ có đồng bộ.

### Checklist nghiệm thu
- [ ] Bộ lọc hoạt động ở Scan Results, Device Inventory, Infrastructure table, report lists và TCP Port Tester; bộ đếm hiển thị đúng.
- [ ] Có thể chọn đúng một IP và nhiều IP bằng Ctrl/Shift ở từng danh sách hỗ trợ selection.
- [ ] Ping lại chỉ các IP đang chọn; không phát sinh scan CIDR.
- [ ] Stop giữa chừng vẫn giữ kết quả hoàn tất, không đánh dấu IP chưa thử thành offline.
- [ ] Filter không xóa bản ghi khỏi inventory hoặc thay đổi dữ liệu gốc.
- [ ] Discovery hostname/MAC/OUI/TCP ports được giữ nguyên sau Ping lẻ/theo nhóm.
- [ ] Xác nhận nhóm lớn, giới hạn 4.096 IP, concurrency cap và UI không bị đóng băng.


## XII. RESPONSIVE LAYOUT VÀ POPUP CHO CÔNG CỤ PHỤ

- Công cụ được xác định là phụ không nên chiếm vùng hiển thị thường trực của tác vụ chính. Dùng `Popup` neo `PlacementTarget` vào button khi phù hợp; giữ nguyên tên control và handler của công cụ để không phá logic hiện có.
- Popup cần có giới hạn kích thước theo `ActualWidth`/`ActualHeight` cửa sổ, `ScrollViewer` nội bộ, nút đóng, hỗ trợ `Esc` và hành vi đóng khi nhấn ngoài nếu đó là kỳ vọng UX. Không đặt popup vượt quá vùng làm việc màn hình.
- Với form có nhiều input, dùng `WrapPanel` hoặc Grid có breakpoint/`SizeChanged` rõ ràng để nhóm control tự xuống dòng khi chiều rộng giảm. Không dùng chiều rộng cứng lớn cho toàn bộ hàng trên màn hình nhỏ.
- Toolbar bộ lọc và thao tác phải wrap. DataGrid/list là vùng nhận `*` để chiếm phần không gian còn lại; không đặt height cố định lớn lên input panel.
- DataGrid phải giữ khả năng xem đủ dữ liệu: bật horizontal/vertical scrolling, virtualization và `ToolTip` cho cell bị trimming. Với bảng rộng, có thể `FrozenColumnCount` cho cột định danh/trạng thái quan trọng; không bỏ cột nghiệp vụ chỉ nhằm ép fit.
- Khi dùng `Window.SizeChanged`, chỉ điều chỉnh các token bố cục như sidebar width, margin và popup max-height. Tránh thay đổi collection hoặc chạy I/O trong event resize.
- Kiểm thử tối thiểu ở cửa sổ rộng, cửa sổ hẹp gần MinWidth, chiều cao thấp gần MinHeight và Display Scaling 100%/125%/150%.


## X. Chuẩn form responsive, button spacing và ComboBox dùng chung

- Form cấu hình chính nên dùng `Grid` với cột có tỷ lệ được chủ đích; tránh đặt input và action button trong cùng một `WrapPanel` khiến button bị xen giữa các trường khi wrap.
- Các trường ngắn như CIDR, Timeout, Concurrency phải đồng bộ `MinHeight`, font, padding, label margin và vertical alignment. Với form có trường danh sách dài như TCP Ports, cho trường này thêm không gian ngang.
- Responsive dựa trên chiều rộng thực tế của vùng form. Khi hẹp, để CIDR/TCP Ports span toàn chiều rộng; Timeout và concurrency có thể chia hai cột. Khi rộng, trở về một hàng nhiều cột. Việc đổi layout chỉ thay đổi Grid row/column/span và margin, không tạo lại control.
- Tách trường nhập, tùy chọn checkbox và action button thành các nhóm riêng. Nhóm hành động gồm bắt đầu/dừng/cập nhật OUI; nhóm trạng thái/ProgressBar wrap theo không gian còn lại. Filter toolbar và action Ping-selection cũng nên tách hàng nếu có nguy cơ lẫn chức năng.
- Padding khởi điểm: Primary Button `14,6`; Secondary Button `12,5`; thao tác compact có thể `9–10,5`. Điều chỉnh theo nhãn thực tế, không giảm vùng bấm dưới mức dễ thao tác.
- Style ComboBox/ComboBoxItem thống nhất ở `Styles/ControlStyles.xaml`, được merge trong `App.xaml`. ComboBox có nền nhẹ, viền mảnh, radius 8; popup radius 10, shadow rất nhẹ; item có hover/selected/focus state. Không tạo style ngầm lặp lại ở từng Window/UserControl.
- Sau khi thay XAML, kiểm tra resource dictionary pack URI, event handler, StaticResource, combo selection/binding, dropdown open/close, keyboard navigation và hiển thị trong các UserControl/Window khác nhau.


## Quy tắc selection trong DataGrid kết quả scan

- Ưu tiên dùng `DataGrid.SelectedItems`/`DataGridRow.IsSelected` làm nguồn selection duy nhất; không lưu thêm một cờ chọn độc lập trên model domain nếu không có nhu cầu lưu bền vững.
- Checkbox hiển thị trong cột đầu bảng phải bind TwoWay tới `DataGridRow.IsSelected`; click bằng chuột cần đảm bảo thao tác một lần và đồng bộ với `SelectedItems`.
- Checkbox header chỉ thao tác các dòng hiện đang hiển thị theo filter; không âm thầm mở rộng thành toàn bộ nguồn dữ liệu khi người dùng đang lọc.
- Các thao tác nhóm (Ping lại, copy, export selection nếu có) phải lấy IP từ `SelectedItems`, loại trùng và giữ giới hạn concurrency/cancellation của service hiện có.
- Sau thao tác thay thế item trong `ObservableCollection`, phải khôi phục selection có chủ đích nếu UX yêu cầu; không để checkbox và trạng thái DataGrid lệch nhau.
- Selection là trạng thái giao diện tạm thời, không được xuất vào CSV hoặc lưu vào Device Inventory.


## Checkbox selection in Scan Results

- Khi bảng cho phép thao tác theo dòng đã chọn, thể hiện selection bằng checkbox rõ ràng ở cột đầu; màu nền dòng chỉ là tín hiệu bổ sung.
- Checkbox từng dòng phải đồng bộ với `DataGridRow.IsSelected` và `DataGrid.SelectedItems`, không thêm thuộc tính selection vào model nghiệp vụ nếu trạng thái chỉ phục vụ UI.
- Header checkbox chỉ thao tác các hàng đang thấy sau bộ lọc; trạng thái header phải phản ánh none/partial/all.
- Các thao tác nhóm như Ping lại phải lấy đúng IP từ `SelectedItems`, giữ giới hạn concurrency, timeout, progress và cancellation của service.
- Khi thay thế object kết quả trong collection sau Ping, khôi phục selection theo khóa IP nếu UX cần giữ các dòng đã chọn.


## Quy tắc phản hồi của Context Menu

- Menu ngữ cảnh dùng chuột phải phải phản hồi theo một thao tác click thông thường, không dùng timer/long-press trong code ứng dụng.
- Không trì hoãn mở menu bằng `DispatcherPriority.Background`; chỉ defer nếu có lý do xử lý routed event cụ thể và đã đo được lợi ích.
- `PopupAnimation` nên là `None` khi ưu tiên phản hồi tức thời. Tránh áp dụng `BlurEffect` toàn vùng nội dung khi mở menu vì có thể gây chi phí render không cần thiết.
- Giữ menu chỉnh sửa mặc định của `TextBox`/`PasswordBox`; việc này quan trọng hơn hành vi menu tùy chỉnh trên vùng nhập liệu.
- Với WPF desktop, có thể mở menu ở `PreviewMouseRightButtonUp` để đảm bảo thao tác chuột phải hoàn tất rồi hiển thị ngay; không yêu cầu người dùng giữ nút.
