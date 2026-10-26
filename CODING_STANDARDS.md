# QUY TẮC ĐẶT TÊN VÀ GHI CHÚ CODE (CODING STANDARDS)

**Dự án:** NetworkTools (.NET WPF / C#)  
**Cập nhật:** 2026-10-26 (bổ sung LAN Device Discovery Pro, Device Inventory và quy tắc ưu tiên bố cục)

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


## Device Inventory và lưu trữ danh mục thiết bị

### Kiến trúc và dữ liệu

- Model dữ liệu: `Models/InventoryDevice.cs` (`InventoryDevice`).
- Service: `Services/DeviceInventoryService.cs`; chịu trách nhiệm tải/lưu JSON và hợp nhất `HostScanResult` vào inventory.
- UI: `Views/DeviceInventoryWindow.xaml` / `.xaml.cs`; `MainWindow` chỉ mở cửa sổ và chuyển kết quả scan đã có. Không đặt logic đọc/ghi JSON, hợp nhất dữ liệu hoặc quy tắc phân loại vào XAML.
- File lưu cục bộ: `%LOCALAPPDATA%\NetworkTools\device-inventory.json`. Đây là inventory trên máy người dùng, không phải database dùng chung toàn doanh nghiệp.
- `Save()` hiện ghi dữ liệu JSON vào file tạm rồi thay file chính; giữ cách ghi an toàn này nếu sửa luồng lưu.
- `Load()` hiện trả collection rỗng nếu file không tồn tại hoặc đọc/deserialize bị lỗi. Khi cải tiến, cần thêm logging/thông báo lỗi rõ ràng để không làm người dùng hiểu nhầm rằng inventory thực sự rỗng; không báo lưu thành công nếu ghi file thất bại.

### Quy tắc hợp nhất và giữ dữ liệu người dùng

- Implementation hiện hợp nhất bản ghi theo `IpAddress`. Khi IP đã tồn tại, cập nhật các trường quan sát từ scan như hostname, MAC, manufacturer/OUI, open ports, status, Ping RTT và `LastSeen`.
- Phải giữ trường người dùng quản lý: `DeviceType`, `Notes`, `FirstSeen`. Không thay thế các giá trị đã có bằng placeholder như `—` hoặc `Not scanned`.
- Phân loại hiện là thao tác chọn thủ công; không tự suy đoán loại thiết bị chỉ bằng hostname, OUI hoặc port.
- Giới hạn đã biết: dùng IP làm khóa có thể gộp nhầm thiết bị khi DHCP cấp lại địa chỉ, thiết bị được thay thế hoặc có IP conflict. Không coi một IP record là một thiết bị vật lý đã xác minh. Nâng cấp tương lai có thể dùng MAC đã xác minh và lịch sử đổi IP, nhưng cần xử lý NIC thay đổi, thiết bị định tuyến và MAC không quan sát được.
- Không tự động đồng bộ với SNMP, Active Directory, LLDP hoặc CMDB nếu chưa được yêu cầu và chưa có nguồn dữ liệu/cấu hình xác thực phù hợp.

### Navigation và UI inventory

- Giữ hai mục điều hướng rõ ràng: `Danh sách scan` và `Thông tin thiết bị`. Ở phiên bản hiện tại chúng là hai cách trình bày dựa trên cùng collection inventory đã hợp nhất, không phải hai store độc lập hoặc lịch sử phiên scan riêng.
- `Danh sách scan` dùng bảng tập trung vào IP, hostname, MAC, trạng thái và thời điểm thấy gần nhất. `Thông tin thiết bị` dùng danh sách thẻ dọc cho hồ sơ thiết bị và phân loại.
- Thứ bậc hiển thị thẻ: IP lớn/nổi bật nhất; hostname tiếp theo; manufacturer; status/MAC; device type và TCP ports; LastSeen/metadata phụ nhỏ hơn. Giữ chữ dễ đọc và cho phép cuộn, không thu nhỏ typography để tăng mật độ.
- Danh mục loại: `Máy tính`, `Máy tính công nghiệp`, `Máy in`, `Switch`, `Router Wi-Fi`, `Access Point`, `Firewall`, `Switch core`, `Laptop`, `Điện thoại`, `Camera`, `Server`, `Khác`, `Chưa phân loại`.
- Các bộ đếm hiện có phải lấy từ `_inventory`: tổng record, record `Status == "Online"`, record có MAC và record `DeviceType == "Chưa phân loại"`. Chỉ số `Online gần nhất` lấy từ trạng thái scan đã lưu gần nhất, không phải watcher realtime.
- Phân loại/ghi chú cần được lưu rõ ràng sau thao tác người dùng; scan tiếp theo không được tự xóa lựa chọn thủ công.

### CSV và kiểm thử

- CSV inventory gồm IP, hostname, MAC, manufacturer, device type, status, Ping RTT, open TCP ports, FirstSeen, LastSeen và Notes.
- Escape các trường có dấu phẩy, dấu nháy hoặc xuống dòng; dùng UTF-8 BOM để giữ tiếng Việt khi mở bằng Excel.
- Kiểm thử lưu/mở lại JSON, bản ghi mới, hợp nhất scan trùng IP, giữ `DeviceType`/`Notes`/`FirstSeen`, cập nhật `LastSeen`, tìm kiếm, đổi loại, CSV, file JSON lỗi/không có quyền và dữ liệu dài.
- Khi ghi tài liệu, phân biệt phần đã được tích hợp vào source với phần đã được build, chạy và kiểm thử thực tế trên Windows.

## IX. QUY TẮC ƯU TIÊN BỐ CỤC THEO YÊU CẦU NGƯỜI DÙNG

Tài liệu bắt buộc: [`AI_UI_LAYOUT_RULES.md`](AI_UI_LAYOUT_RULES.md).

- Nếu người dùng chỉ định khu vực nào là **chính**, phải dành phần lớn không gian hiển thị hữu ích cho khu vực đó; khu vực **phụ** chỉ chiếm không gian cần thiết. Không chia diện tích đều chỉ để cân đối thị giác.
- Với tác vụ có vùng nhập liệu và bảng kết quả, nếu người dùng ưu tiên kết quả thì phần nhập liệu phải gọn (`Auto`), bảng kết quả nhận chiều cao/chiều rộng còn lại (`*`).
- Nếu người dùng yêu cầu **tối giản**, áp dụng thiết kế minimal: bỏ trang trí không cần thiết, giữ chức năng, readability, contrast và kích thước tương tác. Không tự thêm hiệu ứng hoặc thành phần trang trí.
- Nếu người dùng yêu cầu **làm đẹp/cao cấp/polished/Liquid Glass**, nâng mức hoàn thiện về phân cấp typography, spacing, màu semantic, trạng thái tương tác và hiệu ứng tinh tế; không thêm trang trí gây rối hoặc làm chậm.
- Mức ưu tiên cụ thể của người dùng vượt trên bố cục mặc định hoặc sự cân đối hình thức. Luôn kiểm tra resize, clipping, control/event name và khả năng đọc trước khi bàn giao.
- Với NetworkTools, `LAN Device Discovery Pro` và bảng kết quả là vùng chính; `Subnet calculator` và `Kết quả subnet` là vùng phụ. Trong cửa sổ inventory, danh sách/thẻ thiết bị là nội dung chính; sidebar là điều hướng phụ.
