# Tiêu chuẩn thiết kế UI chuyên nghiệp cho ứng dụng WPF/XAML

> **Mục tiêu:** Cung cấp bộ quy tắc thực tế, nhất quán và dễ áp dụng cho giao diện desktop WPF: spacing, margin/padding, typography, kích thước control, bố cục theo tình huống, khả năng co giãn, accessibility và cách tổ chức Design System.
>
> **Phạm vi:** Ứng dụng Windows desktop dùng WPF/XAML. Các con số dưới đây là **design tokens khuyến nghị**, không phải quy chuẩn bắt buộc duy nhất của Microsoft. Hãy dùng chúng như điểm khởi đầu, sau đó kiểm chứng trên giao diện thực tế.

---

## 1. Nguyên tắc nền tảng

1. **Nhất quán quan trọng hơn độ chính xác tuyệt đối:** chọn một thang spacing và dùng xuyên suốt ứng dụng.
2. **Ưu tiên layout co giãn:** dùng `Grid`, `DockPanel`, `StackPanel`, `WrapPanel`, `MinWidth`, `MaxWidth` và `*` sizing phù hợp; tránh định vị mọi thứ bằng kích thước cố định.
3. **Tách cấu trúc khỏi trang trí:** bố cục trong XAML; màu sắc, typography và style dùng chung trong `ResourceDictionary`.
4. **Thiết kế theo nội dung và tác vụ:** form nhập liệu, dashboard, bảng dữ liệu và công cụ kỹ thuật cần các quy tắc bố cục khác nhau.
5. **Không chỉ dựa vào màu sắc:** trạng thái cần có nhãn, biểu tượng hoặc nội dung chữ đi kèm.
6. **Kiểm tra ở DPI thực tế:** WPF dùng đơn vị device-independent (1/96 inch); Windows Display Scaling ảnh hưởng số pixel hiển thị.
7. **Ưu tiên khả năng đọc và thao tác:** không giảm chữ hoặc thu nhỏ nút chỉ để nhét thêm nội dung.

---

## 2. Hệ thống spacing (Margin, Padding, Gap)

### 2.1. Thang spacing đề xuất

Dùng bội số của 4 để tạo nhịp điệu thị giác nhất quán.

| Token | Giá trị WPF | Dùng cho |
|---|---:|---|
| `Space.0` | 0 | Bỏ khoảng cách khi cần |
| `Space.1` | 4 | Khoảng cách rất nhỏ: icon với chữ, chi tiết sát nhau |
| `Space.2` | 8 | Khoảng cách trong nhóm control nhỏ |
| `Space.3` | 12 | Khoảng cách giữa label và control, các phần tử gần nhau |
| `Space.4` | 16 | Khoảng cách chuẩn giữa các control hoặc padding cơ bản |
| `Space.5` | 20 | Nhóm nội dung vừa |
| `Space.6` | 24 | Khoảng cách giữa các nhóm nội dung |
| `Space.8` | 32 | Phân tách section |
| `Space.10` | 40 | Khoảng cách lớn giữa các vùng |
| `Space.12` | 48 | Phân tách khu vực lớn |
| `Space.16` | 64 | Khoảng trống đặc biệt lớn, dùng có chủ đích |

**Quy tắc:** không cần dùng tất cả giá trị ở mọi màn hình. Thông thường, 8, 12, 16, 24 và 32 sẽ chiếm phần lớn trường hợp.

### 2.2. Phân biệt Margin, Padding và khoảng cách giữa phần tử

- **Margin:** khoảng trống bên ngoài control, tách control khỏi phần tử khác.
- **Padding:** khoảng trống bên trong control hoặc vùng chứa, giữa nội dung và biên.
- **Gap:** khoảng cách giữa các phần tử trong một nhóm. WPF không có thuộc tính `Gap` chung cho mọi Panel; có thể dùng `Margin` nhất quán hoặc một panel tùy chỉnh phù hợp.

Ví dụ:
- Padding của vùng nội dung chính: 24.
- Khoảng cách giữa hai section: 24–32.
- Khoảng cách giữa label và input: 6–8.
- Khoảng cách giữa hai input cùng nhóm: 12–16.
- Khoảng cách icon và text trong button: 8.
- Padding của button: ngang 12–16, dọc 8–10 tùy chiều cao.

### 2.3. Token theo ngữ cảnh

| Vị trí | Giá trị khuyến nghị |
|---|---|
| Padding cửa sổ / vùng nội dung chính | 20–32 |
| Padding panel hoặc card | 16–24 |
| Padding vùng form nhỏ | 16–20 |
| Khoảng cách giữa các section | 24–32 |
| Khoảng cách giữa các trường form | 12–16 |
| Label đến input | 6–8 |
| Khoảng cách giữa các button cùng nhóm | 8 |
| Icon đến nhãn | 6–8 |
| Padding trong DataGrid cell | ngang 8–12, dọc 6–10 |
| Khoảng cách giữa tiêu đề và mô tả | 4–8 |
| Khoảng cách giữa tiêu đề section và nội dung | 12–16 |
| Khoảng cách giữa sidebar và vùng nội dung | 0–24, tùy cấu trúc |
| Khoảng cách giữa các nhóm toolbar | 12–16 |

Các giá trị là điểm bắt đầu. Với bảng dữ liệu dày đặc, có thể dùng spacing thấp hơn nhưng phải giữ khả năng đọc và thao tác.

### 2.4. Quy tắc dùng Margin

- Chọn một quy ước thống nhất: hoặc chủ yếu dùng `Margin` trên phần tử con, hoặc dùng các panel/helper có spacing; tránh trộn nhiều quy ước tùy tiện.
- Không cộng dồn margin ở cả cha và con nếu không chủ đích.
- Tránh `Margin="17,13,19,11"` lặp lại khắp nơi; ưu tiên các token chuẩn.
- Dùng `Grid` với hàng/cột dành cho cấu trúc chính; margin dùng cho tinh chỉnh nhỏ, không thay thế cấu trúc layout.
- Với danh sách động, kiểm soát khoảng cách qua `ItemContainerStyle` hoặc template.
- Kiểm tra các margin bên ngoài ở mép cửa sổ để tránh nội dung bị lệch hoặc quá sát.

---

## 3. Font chữ và Typography

### 3.1. Font family

**Lựa chọn mặc định:**
- `Segoe UI`: lựa chọn an toàn, phù hợp giao diện Windows hiện đại.
- `Segoe UI Variable`: cân nhắc khi môi trường triển khai hỗ trợ tốt và đã kiểm thử.
- Font chuyên biệt cho mã hoặc số liệu kỹ thuật chỉ nên dùng ở khu vực cần căn chỉnh ký tự; ví dụ `Consolas`.

**Nguyên tắc:**
- Dùng tối đa 1 font UI chính và 1 font monospace phụ.
- Tránh dùng font trang trí trong phần mềm doanh nghiệp.
- Không dựa vào font chưa chắc có trên máy người dùng nếu chưa đóng gói hoặc có phương án thay thế.
- Kiểm tra tiếng Việt có dấu, ký tự đặc biệt và các chuỗi dài.

### 3.2. Thang font size khuyến nghị

Đơn vị `FontSize` của WPF là device-independent units, thường được cảm nhận gần với point nhưng không nên nhầm với pixel vật lý.

| Token | Size | Dùng cho |
|---|---:|---|
| `Font.Caption` | 11–12 | Metadata phụ, chú thích; không dùng cho nội dung quan trọng |
| `Font.Small` | 12 | Nhãn phụ, trạng thái phụ |
| `Font.Body` | 13–14 | Nội dung ứng dụng, label, input, menu |
| `Font.BodyStrong` | 14 | Nội dung cần nhấn mạnh |
| `Font.Subtitle` | 16 | Tiêu đề nhóm nhỏ, nội dung nổi bật |
| `Font.Heading3` | 18 | Tiêu đề section |
| `Font.Heading2` | 20–22 | Tiêu đề trang hoặc nhóm lớn |
| `Font.Heading1` | 24–28 | Tiêu đề chính |
| `Font.Display` | 30–36 | Chỉ dùng cho số liệu/tiêu đề đặc biệt trong dashboard |

**Khuyến nghị thực tế:** ứng dụng desktop doanh nghiệp thường hoạt động tốt với body 13–14, tiêu đề section 18, tiêu đề trang 24–28. Không nên dùng chữ 10–11 cho thông tin mà người dùng cần đọc thường xuyên.

### 3.3. Font weight

| Trọng lượng | Khi dùng |
|---|---|
| `Normal` / 400 | Nội dung thông thường |
| `Medium` / 500 | Nhãn điều khiển, tiêu đề phụ, nút nếu font hỗ trợ |
| `SemiBold` / 600 | Tiêu đề section, số liệu nổi bật |
| `Bold` / 700 | Chỉ dùng cho điểm nhấn quan trọng |

Không in đậm mọi thứ. Hãy tạo thứ bậc bằng kích thước, khoảng trắng và trọng lượng chữ cùng nhau.

### 3.4. Line height và độ dài văn bản

- Với văn bản nhiều dòng, ưu tiên khoảng cách dòng thoáng và tránh ép chiều cao cố định.
- Dùng `TextWrapping="Wrap"` cho mô tả dài.
- Tránh cắt nội dung quan trọng bằng `TextTrimming` nếu không có tooltip hoặc cách xem đầy đủ.
- Không đặt `Height` cố định cho vùng text có thể thay đổi ngôn ngữ hoặc độ dài.
- Kiểm tra chuỗi tiếng Việt dài, từ kỹ thuật, đường dẫn và địa chỉ IP.

### 3.5. Typography cho dữ liệu kỹ thuật

Với IP, subnet mask, MAC address, port, thời gian và log:
- Dùng font UI thông thường nếu dễ đọc.
- Có thể dùng `Consolas` cho log hoặc khối dữ liệu cần căn cột theo ký tự.
- Không đổi toàn bộ ứng dụng sang font monospace.
- Căn chỉnh số liệu có ý nghĩa theo cột; không dùng khoảng trắng để giả lập bảng.

---

## 4. Kích thước control và vùng tương tác

Các kích thước dưới đây là mục tiêu thiết kế thực tế, không phải giới hạn bắt buộc của WPF.

| Control | Chiều cao gợi ý | Ghi chú |
|---|---:|---|
| Button tiêu chuẩn | 32–40 | 36 là điểm bắt đầu phổ biến |
| Button chính / hành động quan trọng | 36–44 | Giữ nhãn rõ ràng |
| TextBox / ComboBox | 32–40 | Đồng bộ với button cùng hàng |
| CheckBox / RadioButton | vùng tương tác khoảng 24–32 trở lên | Chừa vùng bấm đủ rộng |
| Tab header | 36–44 | Phụ thuộc style |
| Toolbar | 40–48 | Tránh nhồi quá nhiều nút |
| Sidebar item | 36–44 | Có trạng thái hover/selected/focus |
| DataGrid row | 32–40 | Dense mode có thể thấp hơn nếu phù hợp |
| Icon trong control | 16–20 | Icon lớn hơn chỉ khi cần |
| Tooltip / helper text | 12–13 font | Không dùng làm nơi chứa hướng dẫn quan trọng duy nhất |

**Lưu ý:** target tương tác 40–44 DIP thường thoải mái hơn, nhưng desktop có thể cần bố cục dày đặc. Hãy ưu tiên thao tác bằng chuột, bàn phím và độ phân giải thực tế; không áp dụng một kích thước cứng cho mọi control.

---

## 5. Quy tắc màu, đường viền và bo góc

### 5.1. Màu sắc

Xây dựng màu theo vai trò thay vì rải mã màu trực tiếp:
- `Background`: nền cửa sổ.
- `Surface`: nền panel hoặc card.
- `SurfaceAlt`: nền vùng phụ.
- `TextPrimary`, `TextSecondary`, `TextDisabled`.
- `Border`, `Divider`.
- `Accent`: hành động chính và trạng thái được chọn.
- `Success`, `Warning`, `Error`, `Info`.

Nguyên tắc:
- Một màu nhấn chính và một bộ màu trạng thái.
- Đảm bảo độ tương phản của chữ và control.
- Trạng thái online/offline/error phải có chữ hoặc icon đi kèm.
- Không dùng màu đỏ/xanh làm tín hiệu duy nhất.
- Dark theme cần bộ semantic colors riêng, không chỉ đảo màu nền và chữ.

### 5.2. Border radius

| Token | Giá trị gợi ý | Dùng cho |
|---|---:|---|
| `Radius.Small` | 4 | Input, button vuông vắn |
| `Radius.Medium` | 6–8 | Button, panel, card |
| `Radius.Large` | 10–12 | Card hoặc vùng nổi bật |
| `Radius.Pill` | lớn theo thiết kế | Chip hoặc badge dạng viên thuốc |

Không bo góc mọi thành phần quá mức. DataGrid, vùng log và bảng kỹ thuật thường nên giữ cấu trúc rõ ràng, ít trang trí.

### 5.3. Shadow và elevation

- Chỉ dùng shadow khi cần phân biệt lớp nổi như menu, popup hoặc dialog.
- Tránh shadow đậm quanh mọi card.
- Dùng border và sự khác biệt nền nhẹ để phân nhóm nội dung trước khi thêm hiệu ứng.

---

## 6. Quy tắc bố cục nền tảng

### 6.1. Grid và tỉ lệ

- Dùng `Grid` cho cấu trúc trang: sidebar, header, main content, footer/status bar.
- Dùng `*` cho phần có thể co giãn; dùng `Auto` cho nội dung cần theo kích thước tự nhiên.
- Dùng `MinWidth`/`MinHeight` để bảo vệ khả năng sử dụng, nhưng không đặt quá lớn khiến cửa sổ không thể thu nhỏ.
- Dùng `MaxWidth` cho form hoặc nội dung đọc dài để tránh trải quá rộng.
- Không tạo nhiều hàng/cột cố định nếu nội dung có thể thay đổi.
- Chỉ dùng `ScrollViewer` khi nội dung thực sự cần cuộn; tránh lồng nhiều `ScrollViewer` gây trải nghiệm khó hiểu.

Ví dụ cấu trúc tổng quát:

```xml
<Grid>
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="220" />
        <ColumnDefinition Width="*" />
    </Grid.ColumnDefinitions>

    <Border Grid.Column="0">
        <!-- Sidebar -->
    </Border>

    <Grid Grid.Column="1">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <!-- Header -->
        <!-- Main content -->
        <!-- Status bar -->
    </Grid>
</Grid>
```

Đây chỉ là ví dụ cấu trúc. Chiều rộng sidebar cần được kiểm thử theo nhãn, ngôn ngữ và kích thước cửa sổ.

### 6.2. Lưới căn chỉnh

- Căn lề trái của tiêu đề, mô tả và nội dung trong cùng một vùng.
- Dùng cột label/input nhất quán trong form.
- Không căn chỉnh bằng nhiều `Margin` tùy tiện.
- Với dashboard, ưu tiên các cột co giãn theo chiều rộng khả dụng.
- Không đặt quá nhiều card nhỏ cạnh nhau nếu người dùng phải liên tục đảo mắt giữa chúng.

### 6.3. Chiều rộng nội dung

- Nội dung nhập liệu và cấu hình thường dễ dùng khi được giới hạn chiều rộng.
- Bảng dữ liệu, log và kết quả quét có thể sử dụng toàn bộ chiều rộng còn lại.
- Với màn hình rộng, không nhất thiết kéo tất cả form từ mép trái đến mép phải.
- Với cửa sổ hẹp, chuyển từ hai cột sang một cột hoặc cho phép cuộn hợp lý.

---

## 7. Mẫu bố cục theo từng trường hợp

### 7.1. Ứng dụng desktop có nhiều chức năng

**Dùng khi:** phần mềm có nhiều màn hình, các chức năng liên quan và cần điều hướng thường xuyên.

Bố cục:
- Sidebar trái: khoảng 200–240 DIP làm điểm bắt đầu.
- Header trang: tiêu đề, mô tả ngắn và hành động chính.
- Main content: vùng làm việc co giãn.
- Status bar: chỉ hiển thị trạng thái hữu ích.

Quy tắc:
- Nhóm mục điều hướng theo chức năng.
- Mục đang chọn cần có cả trạng thái thị giác và ngữ nghĩa rõ ràng.
- Trên cửa sổ nhỏ, cân nhắc sidebar thu gọn hoặc điều hướng thay thế.
- Không đưa mọi lệnh vào sidebar; các thao tác theo ngữ cảnh nên nằm trong vùng nội dung.

### 7.2. Form nhập liệu / cài đặt

**Dùng khi:** người dùng nhập IP, subnet, thông số kết nối hoặc cấu hình.

Bố cục:
- Tiêu đề và mô tả ngắn ở đầu trang.
- Các trường liên quan đặt thành nhóm.
- Label nằm trên input khi cần dễ đọc hoặc khi không gian ngang hạn chế.
- Nút chính ở cuối nhóm hoặc vùng hành động dễ tìm.
- Lỗi validation xuất hiện gần trường gây lỗi.

Spacing:
- Label đến input: 6–8.
- Giữa trường: 12–16.
- Giữa nhóm: 24–32.
- Padding vùng form: 20–24.

Quy tắc:
- Không dùng placeholder thay cho label.
- Không đặt quá nhiều trường trong cùng một hàng.
- Chỉ đặt cạnh nhau khi chúng có quan hệ trực tiếp và vẫn đủ rộng.
- Giữ nguyên dữ liệu đã nhập khi validation thất bại.

### 7.3. Dashboard số liệu

**Dùng khi:** cần theo dõi trạng thái, số liệu tổng quan và cảnh báo.

Bố cục:
1. Tiêu đề trang và bộ lọc.
2. Một hàng số liệu quan trọng.
3. Biểu đồ hoặc vùng phân tích nếu thực sự cần.
4. Bảng chi tiết hoặc hoạt động gần đây.

Quy tắc:
- Chỉ ưu tiên các chỉ số hỗ trợ quyết định.
- Dùng kích thước chữ lớn cho số liệu quan trọng, không cho mọi con số.
- Các card cùng hàng nên có padding và quy tắc căn chỉnh nhất quán.
- Không sử dụng quá nhiều màu trạng thái.
- Bảng chi tiết vẫn phải dễ đọc và có thể cuộn.

### 7.4. DataGrid / bảng dữ liệu lớn

**Dùng khi:** danh sách thiết bị, IP scanner, log, kết quả kiểm tra hoặc dữ liệu nghiệp vụ.

Quy tắc:
- Header có độ tương phản đủ tốt và tên cột rõ ràng.
- Chiều cao dòng phổ biến: 32–40 DIP; tùy mật độ dữ liệu.
- Cell padding gợi ý: ngang 8–12, dọc 6–10.
- Căn trái văn bản; căn phải số liệu khi việc so sánh giá trị quan trọng.
- Căn giữa icon hoặc trạng thái ngắn khi có lợi cho việc quét mắt.
- Dùng `TextTrimming` có chủ đích và cung cấp cách xem đầy đủ nội dung dài.
- Chỉ hiển thị các cột thực sự hữu ích; tránh quá nhiều cột hẹp.
- Hỗ trợ chọn dòng, bàn phím và focus visual.
- Dùng virtualization khi phù hợp với dữ liệu lớn.
- Tránh đặt một `ScrollViewer` bên ngoài DataGrid nếu làm mất cơ chế cuộn/virtualization dự kiến.

### 7.5. Network Scanner / công cụ kỹ thuật

**Dùng khi:** cần chạy thao tác, theo dõi tiến trình và đọc kết quả kỹ thuật.

Bố cục đề xuất:
- Khu vực cấu hình: dải IP, timeout, tùy chọn quét.
- Hàng hành động: Start, Stop, Clear/Export nếu có.
- Tóm tắt: tổng số địa chỉ, đã kiểm tra, online, offline, lỗi.
- Tiến trình: progress bar và trạng thái hiện tại.
- Kết quả: DataGrid chiếm phần không gian lớn nhất.
- Log chi tiết đặt ở tab hoặc panel có thể mở rộng.

Quy tắc:
- Khi quét đang chạy, chỉ vô hiệu hóa các tùy chọn thực sự không thể thay đổi an toàn.
- Nút Stop phải dễ tìm khi tác vụ đang chạy.
- Không dùng animation liên tục gây phân tâm.
- Phân biệt trạng thái chưa chạy, đang chạy, hoàn tất, bị hủy và lỗi.
- Giữ giao diện phản hồi tốt; công việc dài không chạy đồng bộ trên UI thread.

### 7.6. Màn hình log / console

**Dùng khi:** cần theo dõi thông báo, lệnh hoặc lỗi.

Quy tắc:
- Font monospace như `Consolas` là lựa chọn phù hợp.
- Dùng nền và màu chữ có độ tương phản tốt.
- Có thể cung cấp nút Clear, Copy, Export, Auto-scroll nếu cần.
- Phân biệt mức độ log bằng nhãn/icon hoặc màu có kiểm soát.
- Không dùng màu sáng bão hòa cho mọi dòng.
- Xử lý lượng log lớn bằng cơ chế giới hạn hoặc virtualized view phù hợp.

### 7.7. Dialog xác nhận / thông báo

Quy tắc:
- Tiêu đề nêu rõ tình huống.
- Nội dung giải thích tác động hoặc hậu quả.
- Nút chính và nút hủy phải có nhãn cụ thể.
- Hành động phá hủy dữ liệu cần được nhận diện rõ, nhưng không lạm dụng cảnh báo.
- Không tạo dialog cho thao tác thường xuyên, có thể hoàn tác dễ dàng.
- Đặt focus mặc định hợp lý; tránh vô tình chọn hành động nguy hiểm.

### 7.8. Màn hình rỗng / loading / error

Mỗi vùng dữ liệu cần có trạng thái:
- **Empty:** giải thích vì sao chưa có dữ liệu và hướng dẫn bước tiếp theo.
- **Loading:** hiển thị tiến trình hoặc thông báo phù hợp.
- **Success:** xác nhận hoàn tất khi điều đó có giá trị.
- **Error:** nói rõ vấn đề, tác động và bước xử lý tiếp theo nếu biết.
- **Partial result:** cho biết dữ liệu chỉ được tải hoặc xử lý một phần.

Không để người dùng nhìn một vùng trắng mà không biết ứng dụng đang làm gì.

### 7.9. Cửa sổ nhỏ / thay đổi kích thước

- Ưu tiên giữ nguyên thứ tự quan trọng của nội dung.
- Chuyển form hai cột thành một cột khi không đủ chiều rộng.
- Sidebar có thể thu gọn nếu ứng dụng hỗ trợ.
- Dùng `MinWidth` hợp lý dựa trên tác vụ, không chỉ theo kích thước thiết kế ban đầu.
- Không cắt mất nút hành động quan trọng.
- Kiểm tra khi Windows scaling là 125%, 150% và các mức phổ biến khác.
- Kiểm tra cả cửa sổ không tối đa hóa và cửa sổ tối đa hóa.

### 7.10. Nội dung dài / bản địa hóa

- Không giả định mọi nhãn đều ngắn.
- Dành thêm chiều rộng cho tiếng Việt, tiếng Đức hoặc các ngôn ngữ có nhãn dài.
- Cho phép text wrap ở mô tả, nhưng giữ label ngắn nếu có thể.
- Tránh chiều cao cố định cho nội dung nhiều dòng.
- Kiểm tra tên thiết bị, đường dẫn, địa chỉ và thông báo lỗi dài.

---

## 8. Accessibility và khả năng sử dụng

- Đảm bảo keyboard navigation và thứ tự Tab hợp lý.
- Có focus visual dễ nhìn.
- Không loại bỏ outline/focus mặc định nếu chưa cung cấp trạng thái thay thế.
- Dùng `AutomationProperties.Name` cho các nút chỉ có icon khi cần.
- Có nhãn rõ ràng cho input; placeholder không thay thế nhãn.
- Đảm bảo độ tương phản chữ/nền.
- Không truyền đạt trạng thái chỉ bằng màu.
- Cho phép người dùng tăng Windows text scaling hoặc Display Scaling trong phạm vi ứng dụng chịu được.
- Kiểm tra thao tác bằng bàn phím, không chỉ bằng chuột.

---

## 9. Tổ chức Design System trong WPF

Một cấu trúc đơn giản có thể bắt đầu như sau:

```text
YourApp/
├── App.xaml
├── MainWindow.xaml
├── Views/
├── ViewModels/
├── Services/
└── Resources/
    ├── Colors.xaml
    ├── Typography.xaml
    ├── Spacing.xaml
    ├── Buttons.xaml
    ├── Inputs.xaml
    ├── DataGrid.xaml
    └── Controls.xaml
```

Không bắt buộc phải tách thành nhiều file ngay từ đầu. Với ứng dụng nhỏ, có thể bắt đầu bằng một hoặc hai `ResourceDictionary`, sau đó tách khi quy mô tăng.

### 9.1. Ví dụ token cơ bản trong XAML

```xml
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

    <!-- Typography -->
    <FontFamily x:Key="FontFamily.UI">Segoe UI</FontFamily>
    <FontFamily x:Key="FontFamily.Mono">Consolas</FontFamily>

    <sys:Double x:Key="FontSize.Caption">12</sys:Double>
    <sys:Double x:Key="FontSize.Body">14</sys:Double>
    <sys:Double x:Key="FontSize.Subtitle">16</sys:Double>
    <sys:Double x:Key="FontSize.SectionTitle">18</sys:Double>
    <sys:Double x:Key="FontSize.PageTitle">26</sys:Double>

    <!-- Spacing -->
    <Thickness x:Key="Padding.Content">24</Thickness>
    <Thickness x:Key="Padding.Panel">16</Thickness>
    <Thickness x:Key="Margin.Section">0,0,0,24</Thickness>
    <Thickness x:Key="Margin.Field">0,0,0,16</Thickness>
</ResourceDictionary>
```

Để dùng `sys:Double`, cần khai báo namespace tương ứng ở đầu dictionary:

```xml
xmlns:sys="clr-namespace:System;assembly=mscorlib"
```

**Lưu ý tương thích:** cách khai báo kiểu `Double` trong XAML có thể phụ thuộc target framework/tooling. Nếu gặp vấn đề, dùng trực tiếp giá trị số trong Style hoặc khai báo token theo cách tương thích với phiên bản .NET của dự án. `Thickness` có thể dùng trực tiếp trong `Setter.Value` hoặc tài nguyên.

Ví dụ dùng token:

```xml
<Border Padding="{StaticResource Padding.Content}">
    <StackPanel>
        <TextBlock
            Text="Network Scanner"
            FontFamily="{StaticResource FontFamily.UI}"
            FontSize="{StaticResource FontSize.PageTitle}"
            FontWeight="SemiBold"
            Margin="{StaticResource Margin.Section}" />

        <!-- Nội dung -->
    </StackPanel>
</Border>
```

### 9.2. Lưu ý về ResourceDictionary

- Nếu dùng `sys:Double`, kiểm tra namespace tương ứng với framework dự án.
- `StaticResource` phù hợp với token cố định; `DynamicResource` hữu ích khi cần thay đổi tài nguyên lúc chạy, chẳng hạn theme.
- Không tạo token cho mọi giá trị lẻ; chỉ trừu tượng hóa những giá trị lặp lại hoặc có ý nghĩa thiết kế.
- Đảm bảo resource được merge đúng trong `App.xaml`.
- Không đổi key resource đã được tham chiếu nếu chưa cập nhật toàn bộ nơi sử dụng.

---

## 10. Checklist nghiệm thu giao diện

### Spacing và alignment
- [ ] Các khoảng cách dựa trên thang spacing nhất quán.
- [ ] Padding bên trong panel/card đồng bộ.
- [ ] Label, input và tiêu đề căn chỉnh đúng.
- [ ] Không có margin cộng dồn hoặc giá trị lẻ không cần thiết.
- [ ] Khoảng cách giữa section đủ rõ để phân nhóm.

### Typography
- [ ] Dùng font UI nhất quán.
- [ ] Body text đủ lớn để đọc lâu dài.
- [ ] Phân cấp tiêu đề rõ ràng.
- [ ] Nội dung tiếng Việt có dấu hiển thị đúng.
- [ ] Text dài không bị cắt mất thông tin quan trọng.

### Layout
- [ ] Cửa sổ co giãn mà không chồng lấn.
- [ ] Không có control quan trọng bị khuất.
- [ ] Form không quá rộng trên màn hình lớn.
- [ ] DataGrid tận dụng không gian hợp lý.
- [ ] Không có `ScrollViewer` lồng nhau gây khó thao tác.

### Interaction và accessibility
- [ ] Button có trạng thái hover, pressed, disabled và focus phù hợp.
- [ ] Có thể thao tác bằng bàn phím.
- [ ] Nút chỉ có icon có tên trợ năng phù hợp.
- [ ] Trạng thái không chỉ phụ thuộc màu sắc.
- [ ] Tooltip không thay thế thông tin thiết yếu.

### Kỹ thuật
- [ ] XAML build thành công.
- [ ] Không có binding error mới.
- [ ] Không mất event handler hoặc command.
- [ ] ResourceDictionary được nạp đúng.
- [ ] Dữ liệu lớn không làm giao diện treo.
- [ ] Đã kiểm tra các mức Display Scaling phổ biến.

---

## 11. Bộ quy tắc mặc định nhanh

Nếu cần bắt đầu ngay, dùng bộ giá trị sau làm baseline:

| Hạng mục | Giá trị khởi điểm |
|---|---|
| Font UI | Segoe UI |
| Font body | 14 |
| Font caption | 12 |
| Font tiêu đề section | 18, SemiBold |
| Font tiêu đề trang | 26, SemiBold |
| Spacing cơ bản | 8 / 12 / 16 / 24 / 32 |
| Padding nội dung chính | 24 |
| Padding panel/card | 16–24 |
| Khoảng cách giữa field | 16 |
| Khoảng cách giữa section | 24–32 |
| Button / input height | 36 |
| Sidebar width | 220, cần kiểm thử |
| DataGrid row height | 34–38 |
| DataGrid cell padding | 8–12 ngang, 6–8 dọc |
| Border radius nhỏ | 4 |
| Border radius tiêu chuẩn | 6–8 |
| Font log/code | Consolas |
| Layout chính | Grid + `Auto` / `*` |
| Theme | Light theme với semantic colors |
| Kiểm thử scaling | 100%, 125%, 150% |

## 12. Kết luận

Không có một con số margin, padding hay font size nào phù hợp tuyệt đối với mọi ứng dụng. Một Design System tốt là hệ thống có quy tắc rõ ràng, sử dụng nhất quán và đã được kiểm thử trong bối cảnh thực tế.

Hãy bắt đầu bằng bộ token mặc định, áp dụng trên một màn hình đại diện, kiểm tra ở các kích thước cửa sổ và Display Scaling khác nhau, rồi mới mở rộng ra toàn ứng dụng.


## 13. Phân bổ không gian theo mức độ ưu tiên và mức trang trí do người dùng yêu cầu

Đọc thêm [`AI_UI_LAYOUT_RULES.md`](AI_UI_LAYOUT_RULES.md) trước khi thiết kế mới hoặc đổi bố cục. Quy tắc cốt lõi:

- Khi người dùng gọi một vùng là **chính**, vùng đó nhận phần lớn không gian hữu ích và khả năng co giãn; vùng **phụ** chỉ giữ kích thước cần thiết. Không chia đều các cột/hàng theo thói quen nếu mức độ quan trọng khác nhau.
- Form điều khiển tác vụ chính phải gọn hơn phần kết quả khi người dùng nói kết quả cần nhiều không gian hơn. Dùng hàng form `Auto` phía trên và vùng kết quả `*` ở dưới; với sidebar phụ, giới hạn chiều rộng và không kéo giãn theo màn hình rộng.
- Yêu cầu **tối giản** nghĩa là loại bỏ trang trí không cần thiết và giảm độ phức tạp thị giác, không giảm accessibility hoặc khả năng đọc.
- Yêu cầu **làm đẹp/cao cấp** nghĩa là nâng độ hoàn thiện có kiểm soát: căn chỉnh, spacing, typography, trạng thái tương tác, icon và layering tinh tế. Không mặc định thêm Liquid Glass nếu không được yêu cầu.
- Ưu tiên theo thứ tự: yêu cầu cụ thể của người dùng → tầm quan trọng của tác vụ/dữ liệu → khả năng sử dụng và accessibility → design system chung → trang trí.
- Khi resize, vùng chính phải nhận thêm không gian trước; không để card phụ lớn lên tương đương hoặc làm giảm vùng hiển thị chính.
