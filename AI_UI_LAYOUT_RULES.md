
## Persistent device inventory and navigation separation
- Keep “Danh sách scan” (scan observations/results) separate from “Thông tin thiết bị” (persistent classified inventory). Do not treat a scan result as a fully curated asset record without preserving the distinction.
- Device inventory is persistent across runs and should merge by IP as a practical starting key while refreshing last-seen/network facts. Device classification and notes must remain user-editable and persist independently from scan data.
- Inventory cards use a clear hierarchy: IP address largest; hostname/device identity next; MAC/manufacturer and status secondary; open ports and last-seen metadata smaller. Cards should be vertically scannable rather than laid out as a dense dashboard grid.
- Device counts must be derived from saved records, never hard-coded or fabricated. Show unclassified counts explicitly.



## 7. Quy tắc điều hướng khung ứng dụng A/B

- Khi người dùng yêu cầu sidebar điều hướng, hãy tạo khung ứng dụng cố định: **A = sidebar mục tổng**, **B = vùng nội dung chính**. Mục điều hướng thay đổi nội dung trong B; không biến mục trang thành nút mở một cửa sổ độc lập nếu người dùng không yêu cầu.
- Các trang cùng thuộc trải nghiệm chính (ví dụ `Danh sách scan`, `Thông tin thiết bị`) nên là page/UserControl được host trong vùng B. Chỉ công cụ chuyên biệt hoặc dialog cài đặt mới mở cửa sổ riêng khi có lý do UX rõ ràng.
- Sidebar giữ độ rộng vừa đủ và nhất quán; trang đang chọn phải có trạng thái trực quan rõ ràng, keyboard focus dễ thấy, và nhãn không chỉ dựa vào icon.
- Nếu có nhóm hành động tiện ích như TCP Port Tester/Settings, tách chúng khỏi nhóm điều hướng nội dung và gắn nhãn nhóm (ví dụ `CÔNG CỤ`).
- Khi chuyển trang, giữ trạng thái/dữ liệu của trang trước nếu hợp lý; không khởi tạo lại tác vụ hoặc mất kết quả chỉ vì đổi mục.


## 8. Infrastructure Management — quản lý hạ tầng

- Bổ sung `Quản lý hạ tầng` như một mục page trong sidebar; nội dung thay đổi trong vùng B, không mở một cửa sổ quản lý riêng.
- Trang quản lý có dashboard báo cáo và ba cách xem cùng một danh mục: **Bảng** là chế độ quản trị đầy đủ; **Sơ đồ 2D** là nhóm thiết bị theo dải CIDR; **Phối cảnh isometric 2.5D** là góc nhìn trực quan. Không gọi 2.5D là 3D camera/scene thật.
- Báo cáo cần hiển thị tổng bản ghi, số đang phản hồi, số không phản hồi theo lần probe mới nhất, số chưa xác minh/dữ liệu cũ, số dải CIDR và số lượng theo loại thiết bị.
- Bảng phải ưu tiên khả năng tìm/sửa: IP, CIDR, hostname, loại thiết bị, hãng/MAC, trạng thái, lý do/bằng chứng, thời điểm/phương pháp probe, vị trí và ghi chú. Dùng DataGrid virtualization.
- Sơ đồ phải nhóm theo CIDR đã lưu; không suy diễn topology vật lý, VLAN hoặc kết nối switch-port nếu không có dữ liệu SNMP/LLDP/CDP. Giới hạn số node để bảo đảm hiệu năng và chỉ rõ phần còn lại xem ở chế độ Bảng.
- Trạng thái phải có freshness và evidence: probe ICMP thành công hoặc TCP handshake mở thành công => có xác nhận phản hồi; TCP Connection refused/RST => chỉ ghi nhận endpoint/firewall trả lời, thống kê riêng và không cộng vào KPI thiết bị đã xác nhận; không có phản hồi trong probe => không phản hồi trong lần kiểm tra đó; lỗi/chưa probe => chưa xác minh; dữ liệu quá 15 phút => dữ liệu cũ. Không dùng màu đỏ/nhãn Offline như kết luận chắc chắn chỉ từ timeout.
- Thông tin vì sao không phản hồi cần truy cập được ngay trong bảng hoặc tooltip, có phương pháp và thời gian kiểm tra.
- Không tự động phân loại phần cứng nếu chưa có phương pháp xác minh. OUI/hostname chỉ là tín hiệu gợi ý, không phải kết luận loại thiết bị.


## 9. Trang quản lý hạ tầng — bảng, sơ đồ và báo cáo

- Đặt dashboard báo cáo phía trên, vùng quản lý thiết bị bên dưới và để vùng bảng/sơ đồ nhận phần chiều cao còn lại. Không để KPI hoặc form thêm thiết bị chiếm phần lớn diện tích.
- Chế độ Bảng ưu tiên đủ cột quản trị và virtualization; bộ lọc/tìm kiếm đặt ở toolbar gọn. Các trường IP, trạng thái, loại, CIDR và lý do phải dễ quét bằng mắt; phần lý do dài có tooltip/chi tiết đầy đủ.
- Chế độ 2D/isometric dùng màu và ký hiệu trạng thái nhất quán nhưng luôn có nhãn bằng chữ. Nhóm thiết bị theo CIDR khi chỉ có dữ liệu subnet; không vẽ đường link vật lý không có bằng chứng.
- Báo cáo phải phân biệt `ICMP phản hồi`/`TCP có dịch vụ mở`, `TCP chủ động từ chối`, `Không phản hồi trong lần kiểm tra`, `Chưa xác minh` và `Dữ liệu cũ`; không gọi timeout là Offline tuyệt đối.
- Với danh mục lớn, giới hạn node sơ đồ và chỉ rõ số bị lược khỏi sơ đồ; chế độ Bảng phải còn khả năng truy cập toàn bộ dữ liệu. Dừng timer/refresh không cần thiết khi page bị ẩn.
- Hiển thị đúng giới hạn nhận diện: OUI có thể gợi ý hãng giao diện mạng, không tự quyết loại phần cứng; không hứa real-time monitoring nếu chỉ có scan theo yêu cầu.


## 10. Công cụ phụ dạng popup và bố cục scan responsive

- Nếu người dùng xác định một công cụ là **phụ**, không để công cụ đó chiếm diện tích thường trực của vùng làm việc chính. Ưu tiên nút gọi popup/flyout neo vào vị trí nút, modal nhỏ hoặc vùng thu gọn; chọn loại phù hợp với tác vụ và khả năng thao tác.
- Popup phải giữ đầy đủ chức năng, đóng được bằng nút đóng, `Esc` và nhấn bên ngoài khi phù hợp; kích thước phải được giới hạn theo vùng làm việc thực tế, có cuộn nội bộ thay vì bị cắt khỏi màn hình.
- Với màn hình rộng, vùng nhập liệu có thể trình bày theo một hàng hoặc vài nhóm cân đối; với màn hình hẹp, dùng `WrapPanel`/Grid responsive để trường tự xuống hàng, không thu nhỏ chữ hoặc control đến mức khó thao tác.
- Vùng nhập liệu của tác vụ chính cần gọn theo chiều cao; bảng/danh sách kết quả nhận phần không gian còn lại. Filter và action toolbar phải wrap thay vì đẩy DataGrid vượt khỏi viewport.
- Khi bảng rộng hơn viewport, bật thanh cuộn ngang và cân nhắc cố định các cột nhận diện quan trọng (ví dụ IP và trạng thái). Không xóa hoặc ẩn dữ liệu quan trọng chỉ để ép tất cả cột vào màn hình nhỏ; dùng tooltip để xem đầy đủ nội dung cell bị rút gọn.
- Cho phép cửa sổ co giãn đến kích thước nhỏ có chủ đích; kiểm tra min width/height, sidebar, popup anchor, cuộn dọc/ngang và Display Scaling. Nếu cần ngưỡng compact, điều chỉnh margin/width có kiểm soát theo `SizeChanged` thay vì tạo nhiều bản sao giao diện.
- Ví dụ NetworkTools: Subnet Calculator là công cụ phụ, mở bằng nút `Subnet calculator` trong popup; vùng scan và DataGrid là khu vực chính, DataGrid chiếm phần còn lại và giữ hai cột IP/trạng thái khi cuộn ngang.


## 11. Quy chuẩn căn chỉnh form nhập, nhóm thao tác và dropdown

- Các trường nhập ngắn/ít ký tự như IPv4/CIDR, Timeout (ms) và Concurrency phải có chiều cao thống nhất, label căn thẳng hàng và khoảng cách label-input đồng bộ. Không dùng `WrapPanel` để tạo bố cục hàng nhập chính nếu cần các cột có tỷ lệ rõ ràng; ưu tiên `Grid` responsive.
- Màn hình rộng: gom các trường cấu hình chính thành một hàng theo tỷ lệ nội dung (ví dụ CIDR rộng, Timeout hẹp, Concurrency vừa, TCP Ports rộng). Không đặt nút thao tác chen vào giữa các trường nhập.
- Màn hình hẹp: bố trí CIDR và trường danh sách dài (TCP Ports) toàn chiều rộng; đặt các trường số ngắn như Timeout/Concurrency cùng hàng nếu còn đủ chỗ. Không ép nội dung nhập dài vào cột hẹp và không thu nhỏ font để nhồi giao diện.
- Tách ba nhóm thị giác: (A) cấu hình nhập liệu, (B) checkbox/tùy chọn, (C) nút thực thi và trạng thái/tiến độ. Nút như Bắt đầu, Dừng, Cập nhật OUI phải ở action group riêng; các thao tác liên quan bộ lọc/chọn dòng cũng không chen lẫn với ô nhập.
- Nút phải có padding vừa đủ: mức khởi điểm 12–14 DIP ngang và 5–6 DIP dọc cho nút thông thường; tránh khoảng cách chữ-viền quá rộng nhưng vẫn đảm bảo vùng bấm thoải mái. Nút chính/phụ trong cùng khu vực phải cùng chiều cao, radius và baseline.
- Dropdown/ComboBox dùng bề mặt nền sáng hơi khác nền trang, viền mảnh, corner radius khoảng 8 DIP; menu thả có radius khoảng 10 DIP, shadow nhẹ, item có hover và selected state rõ. Giữ tương phản và focus indication bằng bàn phím.
- Các style dropdown dùng chung nên đặt trong `Styles/ControlStyles.xaml` và merge từ `App.xaml` để các Window/UserControl nhất quán. Không thêm implicit style trùng lặp ở từng trang nếu đã có style dùng chung.
- Kiểm tra ở ngưỡng responsive theo chiều rộng thực tế của vùng form, không chỉ theo `Window.ActualWidth`; resize qua lại breakpoint nhiều lần phải không mất giá trị input hoặc thay đổi binding/event handler.


## DataGrid có thao tác chọn hàng

- Nếu người dùng yêu cầu chọn một/nhiều hàng và thao tác theo selection, hiển thị checkbox rõ ràng ở cột đầu; không chỉ dựa vào màu nền hàng.
- Checkbox từng dòng phải phản ánh cùng trạng thái với selection thật của DataGrid; header checkbox chỉ chọn các hàng đang hiển thị sau filter.
- Đặt bộ đếm selection và action phụ thuộc selection (ví dụ Ping lại) trong toolbar riêng, tách khỏi bộ lọc tìm kiếm. Có nút Bỏ chọn khi có selection.
- Giữ Ctrl/Shift và bàn phím Ctrl+A nếu phù hợp; trạng thái hover/focus/checked phải đủ tương phản và có AutomationProperties.Name.


## Checkbox và thao tác theo dòng

- Với danh sách dạng bảng có yêu cầu chọn một/nhiều dòng, bổ sung cột checkbox đầu bảng; không chỉ dùng highlight màu để thể hiện selection.
- Checkbox từng dòng phải đồng bộ với selection thật của DataGrid; checkbox header có trạng thái không chọn/một phần/tất cả và chỉ áp dụng cho các dòng đang hiển thị theo filter.
- Bộ đếm selection và thao tác phụ thuộc selection (ví dụ Ping lại lựa chọn, Bỏ chọn) đặt trong toolbar riêng, không chen vào bộ lọc.
- Giữ hỗ trợ chuột và bàn phím (Ctrl/Shift/Ctrl+A/Space), hover, focus, checked và AutomationProperties.Name.


## Phản hồi tức thì của menu chuột phải

- Menu chuột phải phải xuất hiện sau một click chuột phải thông thường, không thiết kế hành vi long-press hoặc yêu cầu giữ nút.
- Không đặt timer hoặc hàng đợi Dispatcher ưu tiên thấp trên đường mở popup. Ưu tiên popup không animation và tránh blur toàn màn hình gây trễ.
- Không thay thế menu Cut/Copy/Paste mặc định trong các vùng nhập liệu.
