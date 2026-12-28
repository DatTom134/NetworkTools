# Hướng dẫn sử dụng NetworkTools

NetworkTools là ứng dụng desktop Windows (WPF / .NET 10) giúp quét mạng LAN IPv4, quản lý danh mục thiết bị/IP, lập sơ đồ 2D/3D, theo dõi thiết bị trọng yếu và xuất báo cáo CSV.

---

## 1. Cài đặt & Cấu trúc thư mục dữ liệu

Khi chạy lần đầu, ứng dụng **tự động tạo** toàn bộ thư mục lưu trữ tại:

```text
%LOCALAPPDATA%\NetworkTools\
├── device-inventory.json   Danh mục thiết bị & IP (mã hóa DPAPI)
├── ip-mac-bindings.json    Lịch sử liên kết IP–MAC (mã hóa DPAPI)
├── departments.json        Danh sách Bộ phận / Phòng ban
├── settings.json           Cài đặt giao diện, cột ẩn, phím tắt, checklist
├── topology-3d-space.json  Cấu trúc xưởng / tầng / vị trí 2D–3D
├── audit-logs\             Nhật ký thay đổi theo tháng (*.jsonl)
├── backups\                Thư mục mặc định lưu các bản sao lưu (.zip)
└── oui.csv                 Cơ sở dữ liệu hãng sản xuất theo MAC (tra cục bộ)
```

> Bạn có thể mở nhanh thư mục này tại **Cài đặt → Dữ liệu → Mở thư mục dữ liệu**.

---

## 2. Quy trình 5 bước cơ bản

1. **Thiết lập Bộ phận / Phòng ban**
   - Mở trang **Hồ sơ thiết bị** → mở popup quản lý Bộ phận để thêm danh sách phòng ban/xưởng của công ty.
2. **Quét dải mạng LAN**
   - Ở trang **Danh sách scan**, nhập dải IPv4/CIDR (ví dụ: `192.168.110.0/24`) → bấm **`Bắt đầu quét`**.
   - Có thể chọn nhiều dòng (`Ctrl`/`Shift`) để **Ping lại**, hoặc bấm **`Tạo / Gắn Hồ sơ`**.
3. **Quản lý hạ tầng & IP trống**
   - Ở trang **Quản lý hạ tầng**: lọc theo dải mạng, loại thiết bị, **bộ phận**, trạng thái.
   - Bấm **`Cột ▾`** (hoặc chuột phải tiêu đề cột) để ẩn/hiện cột không cần thiết.
   - Thiết bị nhiều IP hiển thị nhãn **`+N IP`** — bấm để xem, sao chép hoặc Ping từng IP phụ.
   - Bấm **`Tìm IP trống ▾`** để xem và cấp phát lại các IP ở trạng thái **`Rảnh (Available)`**.
4. **Hoàn thiện Hồ sơ thiết bị**
   - Điền **`Hostname`**, **`Loại thiết bị`**, **`Bộ phận`**, **`Người phụ trách`**, **`Mã tài sản`**, **`Vị trí`**.
   - Khi xóa thẻ thiết bị:
     - Không giữ IP: xóa ngay không cần hỏi.
     - Giữ IP riêng: chuyển về `Rảnh (Available)` (giữ `NetworkCidr` để xuất hiện lại trong Tìm IP trống).
     - Có IP trùng thẻ khác: popup cảnh báo cho phép giữ nguyên ở thẻ kia, gỡ toàn bộ về rảnh, hoặc mở xem thẻ trùng.
5. **Xuất CSV & Sao lưu định kỳ**
   - Bấm **`Xuất CSV`** để chọn đúng các cột cần xuất (hoặc chọn **Mẫu nhanh** + **Chỉ các dòng đang lọc**).
   - Toast thành công có sẵn nút **`Mở thư mục`**.
   - Định kỳ vào **Cài đặt → Dữ liệu → Sao lưu dữ liệu (.zip)**.

---

## 3. Lưu ý an toàn & Bảo mật

- **Không lưu mật khẩu / API Key / token** trong ô **Ghi chú** của thiết bị.
- Dữ liệu `device-inventory.json` và `ip-mac-bindings.json` được **mã hóa bằng Windows DPAPI** gắn theo **tài khoản Windows hiện tại**. Nếu cần chuyển sang máy/tài khoản khác, hãy dùng chức năng **Xuất CSV**.
- **Không chạy song song** phiên bản cũ (chưa hỗ trợ DPAPI) và phiên bản mới trên cùng một máy.
- Bạn có thể mở lại **Hướng dẫn nhanh** & **Danh sách quy trình việc cần làm** bất kỳ lúc nào từ nút **`Quy trình & Hướng dẫn`** ở thanh bên trái.
