# NetworkTools - Refactoring bước 2

## Các thay đổi

- `Services/NetworkCalculator.cs`: thuật toán IPv4, CIDR, Subnet Mask, Wildcard, Network, Broadcast và Host Range.
- `Models/SubnetInfo.cs`: model kết quả.
- `MainWindow.xaml.cs`: đọc định dạng `IPv4/CIDR`, gọi Service và hiển thị kết quả.
- `MainWindow.xaml` và `NetworkTools.csproj` được giữ nguyên.

## Lưu ý

- Giao diện hiện tại chỉ có `txtIpAddress`, không có `txtCidr`; vì vậy code-behind phân tích chuỗi `192.168.1.10/24` từ ô nhập hiện có.
- Dự án dùng SDK-style `.csproj`; các file `.cs` trong thư mục con được tự động đưa vào build.
- `UsableHosts` dùng quy ước: `/0`–`/30` trừ Network/Broadcast; `/31` tính 2 địa chỉ trên liên kết point-to-point; `/32` tính 1 địa chỉ.

## Theo dõi lịch sử IP–MAC

- Khi hoàn tất lượt nhận diện thiết bị, NetworkTools đối chiếu các quan sát IP–MAC theo phạm vi subnet/VLAN và lưu trạng thái cùng nhật ký vào `%LOCALAPPDATA%\NetworkTools\ip-mac-binding-state.json`.
- Mỗi cặp IP–MAC được lưu riêng để giữ lại đầy đủ các MAC khi phát hiện xung đột IP. Lượt quét hoàn tất sẽ đánh dấu `Stale` cho cặp không còn quan sát thấy; lượt bị hủy không làm cũ hóa các bản ghi còn lại.
- Nguồn quan sát hiện tại là ARP cache của Windows (`ARP_Cache`). Không có quan sát không chứng minh thiết bị đã tắt; IP tĩnh offline hoặc bị chặn mọi phản hồi cần được bổ sung từ baseline/agent hay dữ liệu router/switch.
- Chạy kiểm thử bằng `dotnet test ..\NetworkTools.Tests\NetworkTools.Tests.csproj --configuration Release` từ thư mục `NetworkTools`.

## Kết quả quét mạng
- Bảng kết quả hỗ trợ sắp xếp địa chỉ IP tăng dần hoặc giảm dần theo giá trị số; tìm kiếm IP tiếp tục dùng ô tìm kiếm chung.
- Trong trang Quản lí hạ tầng, nhấp chuột phải vào ô thuộc cột Địa chỉ IP để chọn thứ tự host tăng dần hoặc giảm dần.
- Danh mục thiết bị dạng thẻ, danh sách scan và sơ đồ thiết bị cũng sắp xếp host theo giá trị IPv4 số; các bảng có cột IP hỗ trợ cùng thứ tự này.
- ComboBox dùng chung hiệu ứng hover/focus; các Popup đều mở bằng slide/blur in và đóng bằng slide/blur out.
