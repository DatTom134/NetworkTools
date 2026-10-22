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
