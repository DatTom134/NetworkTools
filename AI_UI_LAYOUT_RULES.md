# AI UI Layout Rules — Quy tắc ưu tiên không gian và mức độ hoàn thiện giao diện

> **Quy tắc bắt buộc cho AI khi tạo mới hoặc chỉnh sửa UI của NetworkTools và các dự án khác.** Đọc cùng `CODING_STANDARDS.md` và `wpf_xaml_ui_design_standards.md`.

## 1. Xác định vai trò khu vực trước khi bố trí

Trước khi viết hoặc sửa XAML, phân loại mỗi khu vực theo vai trò mà người dùng mô tả:

- **Khu vực chính / vùng làm việc chính / nội dung ưu tiên:** nơi người dùng dành nhiều thời gian thao tác hoặc cần đọc dữ liệu. Phải được ưu tiên không gian hiển thị lớn nhất, vị trí dễ thấy nhất và khả năng co giãn tốt nhất.
- **Khu vực phụ / công cụ phụ / thông tin ít dùng:** chỉ chiếm diện tích cần thiết; ưu tiên card nhỏ, sidebar, hàng phụ, tab hoặc vùng có thể thu gọn khi phù hợp. Không tự động chia đều không gian giữa khu vực chính và phụ.
- **Khu vực nhập liệu điều khiển một tác vụ chính:** giữ đủ rộng để thao tác thuận tiện, nhưng không được chiếm nhiều chiều cao hơn vùng kết quả nếu người dùng ưu tiên kết quả.

Ngôn ngữ chỉ định mức ưu tiên của người dùng có giá trị cao hơn bố cục mặc định của AI. Nếu người dùng gọi một khu vực là “chính”, AI phải phân bổ phần lớn không gian hữu ích cho khu vực đó; khu vực phụ nhận ít không gian hơn. Không để card phụ lớn ngang card chính chỉ để tạo bố cục đối xứng.

## 2. Phân bổ không gian có chủ đích

- Dùng `Grid` với các hàng/cột `Auto` và `*`; dùng `*` cho vùng chính cần nhận phần không gian còn lại.
- Dùng chiều rộng cố định hoặc giới hạn (`MinWidth`/`MaxWidth`) cho thanh công cụ phụ khi phù hợp; tránh để form phụ kéo giãn theo màn hình rộng.
- Nếu có vùng nhập liệu và bảng kết quả cùng phục vụ một tác vụ, mặc định để vùng nhập liệu ở `Auto`/gọn và bảng kết quả ở `*`. Chỉ đổi quy tắc này khi yêu cầu nghiệp vụ nói rõ điều ngược lại.
- Dữ liệu dạng bảng, log, danh sách thiết bị hoặc kết quả quét thường cần nhiều chiều cao/chiều rộng hơn phần mô tả hoặc cài đặt.
- Đừng dùng chiều cao cố định cho vùng chính cần mở rộng. Chỉ dùng kích thước cố định có chủ đích cho khu vực phụ nhỏ và có giới hạn rõ ràng.
- Màn hình nhỏ phải vẫn dùng được: kiểm tra wrapping, khả năng cuộn và tối thiểu hóa clipping; không xử lý bằng cách thu nhỏ chữ quá mức.
- Không ưu tiên cân đối thị giác hơn mức độ quan trọng của tác vụ. Một bố cục bất đối xứng có chủ đích tốt hơn hai khu vực lớn ngang nhau khi mức độ ưu tiên khác nhau.

## 3. Điều chỉnh mức độ thiết kế theo từ ngữ người dùng

### Khi người dùng yêu cầu “tối giản”

- Dùng chuẩn **minimalist**: chỉ giữ thành phần cần thiết cho tác vụ; bỏ trang trí, badge, shadow, gradient, đường phân cách hoặc mô tả lặp lại nếu không giúp ích.
- Dùng ít màu, viền nhẹ, thứ bậc typography rõ; giữ khoảng trắng có chủ đích nhưng không để khoảng trống lớn vô ích.
- Không tự động thêm Liquid Glass, animation, icon trang trí hoặc thẻ số liệu nếu không được yêu cầu.
- “Tối giản” không có nghĩa là chữ quá nhỏ, nút khó bấm, tương phản kém hoặc ẩn thông tin cần thiết.

### Khi người dùng yêu cầu “làm đẹp”, “cao cấp”, “polished” hoặc “Liquid Glass”

- Nâng tiêu chuẩn về độ hoàn thiện thị giác: lưới căn chỉnh nhất quán, spacing có nhịp, typography phân cấp, màu semantic, trạng thái hover/focus/pressed/disabled, icon phù hợp, viền và shadow tinh tế.
- Dùng gradient/blur/transparency/animation có chọn lọc và có mục đích; ưu tiên hiệu năng, khả năng đọc và accessibility.
- Không đánh đồng “đẹp” với thêm nhiều màu, card, hiệu ứng hoặc khoảng trắng. Chỉ tăng chi tiết trang trí khi giúp phân cấp nội dung hoặc phản hồi tương tác.
- Nêu đúng giới hạn kỹ thuật: hiệu ứng `BlurEffect` của WPF trên nội dung cửa sổ không phải acrylic/blur cấp hệ điều hành.

## 4. Thứ tự ra quyết định khi AI thiết kế UI

1. **Yêu cầu rõ ràng của người dùng:** chức năng, khu vực chính/phụ, tối giản/làm đẹp và tỉ lệ không gian được nêu cụ thể.
2. **Độ ưu tiên tác vụ:** thao tác thường xuyên, dữ liệu quyết định và kết quả quan trọng hơn thông tin phụ.
3. **Khả năng sử dụng:** đọc được, thao tác được bằng chuột/bàn phím, co giãn tốt, accessibility.
4. **Hệ thống thiết kế chung:** spacing, typography, color tokens, radius và styles nhất quán.
5. **Trang trí:** chỉ bổ sung nếu không xung đột với bốn tầng trên.

Nếu yêu cầu có vẻ mâu thuẫn, hãy tuân thủ yêu cầu cụ thể mới nhất mà người dùng nêu cho khu vực đó. Không tự suy diễn rằng mọi cửa sổ đều phải cân đối, tối giản hoặc Liquid Glass.

## 5. Checklist bắt buộc trước khi bàn giao

- [ ] Đã xác định rõ khu vực chính và phụ theo lời người dùng.
- [ ] Khu vực chính thực sự nhận nhiều không gian hơn, không chỉ có màu/tiêu đề nổi bật hơn.
- [ ] Vùng phụ không chiếm diện tích hoặc chiều cao quá mức so với giá trị sử dụng.
- [ ] Mức độ trang trí phù hợp từ khóa “tối giản” hoặc “làm đẹp” mà người dùng yêu cầu.
- [ ] Resize cửa sổ không khiến khu vực chính bị co lại vô lý hoặc bảng chính mất vùng cuộn.
- [ ] Giữ nguyên tên control, event handler, binding và logic nếu yêu cầu chỉ liên quan UI.
- [ ] Kiểm tra XAML, tài nguyên, event handler và build/runtime trên môi trường Windows trước khi khẳng định đã nghiệm thu.

## 6. Ví dụ áp dụng cho NetworkTools

- **Chính:** `LAN Device Discovery Pro` và `Kết quả quét mạng`. Cả hai nằm trong vùng làm việc bên phải; bảng kết quả nhận phần lớn chiều cao còn lại. Panel nhập cấu hình scan nằm phía trên nhưng phải gọn hơn bảng.
- **Phụ:** `Subnet calculator` và `Kết quả subnet`. Hai phần này đặt trong sidebar hẹp bên trái; giữ công cụ hữu ích nhưng không được cạnh tranh không gian với bảng thiết bị.
- Khi cửa sổ cao/rộng hơn, phần diện tích tăng thêm ưu tiên cho bảng quét mạng thay vì tự động tăng chiều cao các panel phụ.

## 7. Device Inventory: tách dữ liệu scan và danh mục thiết bị

- Luôn giữ hai mục điều hướng riêng: **Danh sách scan** và **Thông tin thiết bị**. `Danh sách scan` ưu tiên xem dữ liệu IP/trạng thái/quan sát mạng; `Thông tin thiết bị` ưu tiên đọc và chỉnh sửa danh mục thiết bị lâu dài.
- Không tự mô tả hai mục này là hai kho dữ liệu độc lập nếu implementation đang dùng chung collection đã hợp nhất. Nếu người dùng cần lịch sử từng phiên scan độc lập, phải thiết kế model/store riêng và ghi rõ đó là thay đổi dữ liệu, không chỉ thay đổi UI.
- Dùng sidebar tối giản bên trái cho điều hướng; nội dung chính bên phải. Không để sidebar rộng hơn mức cần thiết hoặc cạnh tranh diện tích với danh sách/thẻ.
- Trong **Thông tin thiết bị**, ưu tiên danh sách thẻ dọc để có thể đọc nhanh nhiều bản ghi; chỉ dùng grid nhiều cột khi người dùng yêu cầu hoặc khi mật độ dữ liệu và kích thước cửa sổ thật sự phù hợp.
- Thứ bậc thông tin trên thẻ: (1) IP address lớn/nổi bật nhất; (2) hostname hoặc tên thiết bị; (3) hãng, trạng thái và MAC; (4) loại thiết bị/chỉnh sửa phân loại; (5) TCP ports mở; (6) thời điểm thấy gần nhất và metadata phụ. Không làm cho metadata nhỏ hơn trở thành thông tin thị giác chính.
- Các loại thiết bị cần hỗ trợ trong NetworkTools: Máy tính, Máy tính công nghiệp, Máy in, Switch, Router Wi-Fi, Access Point, Firewall, Switch core, Laptop, Điện thoại, Camera, Server, Khác, Chưa phân loại. Không tự gán loại thiết bị từ hostname/OUI/port nếu chưa có luật nhận diện đáng tin cậy; trạng thái chưa xác minh phải được biểu diễn rõ.
- Số liệu tổng hợp như tổng thiết bị, online gần nhất, có MAC và chưa phân loại phải được tính từ record thực tế đang lưu; tuyệt đối không hard-code, tạo số giả hoặc gọi bộ đếm online gần nhất là giám sát real-time.
- Lưu trữ inventory hiện dùng `%LOCALAPPDATA%\NetworkTools\device-inventory.json`. Khi hợp nhất scan mới, cập nhật trường quan sát (hostname, MAC, hãng, trạng thái, Ping/TCP, LastSeen) nhưng giữ các trường người dùng quản lý như `DeviceType`, `Notes` và `FirstSeen`.
- Khóa hợp nhất hiện tại là IP, nên tài liệu/giao diện không được khẳng định một IP record luôn đồng nghĩa với một thiết bị vật lý duy nhất. Cần nêu giới hạn DHCP, thiết bị thay thế và IP conflict; thiết kế dùng MAC/lịch sử đổi IP như một bước nâng cấp riêng.
- Khi thay đổi card hoặc danh mục, phải giữ tìm kiếm, khả năng cuộn, thao tác bàn phím, đọc được dữ liệu dài, responsive resize và không thu nhỏ chữ để nhét nhiều card hơn.
- Khi thiết kế theo yêu cầu “tối giản”, giữ sidebar và thẻ sạch, ít trang trí; khi người dùng yêu cầu “làm đẹp/cao cấp/Liquid Glass”, chỉ tăng polish mà không làm giảm khả năng đọc và phân cấp IP/hostname.

## 8. Checklist riêng cho Device Inventory

- [ ] Danh sách scan và Thông tin thiết bị là hai mục dễ phân biệt về mục đích và trạng thái điều hướng.
- [ ] IP và hostname có thứ bậc nổi bật hơn hãng/MAC; metadata ít quan trọng không lấn át tên định danh.
- [ ] Các bộ đếm lấy từ inventory thực, có định nghĩa rõ và không giả vờ là số liệu realtime.
- [ ] Phân loại và ghi chú do người dùng chỉnh sửa được giữ sau lần scan tiếp theo.
- [ ] Danh mục tồn tại sau khi đóng/mở ứng dụng; lỗi đọc/ghi được phân biệt với inventory rỗng.
- [ ] Không tuyên bố số IP record là số thiết bị vật lý duy nhất nếu chưa xử lý DHCP/IP conflict.
- [ ] Kiểm tra resize, cuộn danh sách, tìm kiếm, bàn phím, text dài và scaling 100%/125%/150%.
