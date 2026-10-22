# QUY TẮC ĐẶT TÊN VÀ GHI CHÚ CODE (CODING STANDARDS)

**Dự án:** NetworkTools (.NET WPF / C#)

---

## I. QUY TẮC ĐẶT TÊN (NAMING CONVENTIONS)

Áp dụng nhất quán các chuẩn quy đặt tên giúp mã nguồn dễ đọc, dễ bảo trì và tối ưu cho việc hỗ trợ bởi các công cụ AI.

### 1. Thư mục và File

- **Thư mục (Folders):** Sử dụng **PascalCase** (Viết hoa chữ cái đầu mỗi từ), là danh từ số nhiều thể hiện vai trò.
  - _Ví dụ:_ `Views`, `Models`, `Services`, `Helpers`.
- **File C# (.cs):** Sử dụng **PascalCase**, tên file trùng khớp 100% với tên Class/Interface chính bên trong.
  - _Ví dụ:_ `NetworkCalculator.cs`, `SubnetModel.cs`.
- **File Giao diện (.xaml):** Sử dụng **PascalCase**.
  - _Ví dụ:_ `MainWindow.xaml`, `SubnetAnalyzerView.xaml`.

### 2. Lớp, Giao diện và Enum (Classes, Interfaces & Enums)

- **Class & Struct:** Sử dụng **PascalCase**, tên class là danh từ hoặc cụm danh từ.
  - _Ví dụ:_ `NetworkCalculator`, `IpAddressHelper`.
- **Interface:** Bắt đầu bằng chữ `I` + **PascalCase**.
  - _Ví dụ:_ `INetworkService`, `ISubnetCalculator`.
- **Enum:** Tên Enum và các giá trị bên trong sử dụng **PascalCase**.
  - _Ví dụ:_
    ```csharp
    public enum NetworkClass
    {
        ClassA,
        ClassB,
        ClassC
    }
    ```

### 3. Biến và Hằng số (Variables & Constants)

- **Biến cục bộ (Local Variables) & Tham số (Parameters):** Sử dụng **camelCase** (Viết thường chữ cái đầu, các từ sau viết hoa chữ đầu).
  - _Ví dụ:_ `ipAddress`, `subnetMask`, `cidrValue`.
- **Biến thành viên Riêng tư (Private Fields):** Bắt đầu bằng dấu gạch dưới `_` + **camelCase**.
  - _Ví dụ:_ `private string _networkAddress;`, `private int _totalHosts;`.
- **Hằng số (Constants):** Sử dụng **ALL_CAPS** (Viết hoa toàn bộ, phân cách bằng gạch dưới `_`).
  - _Ví dụ:_ `public const int MAX_CIDR = 32;`, `public const int MIN_CIDR = 0;`.

### 4. Hàm và Phương thức (Methods & Events)

- **Hàm (Methods):** Sử dụng **PascalCase**, bắt đầu bằng một Động từ mô tả hành động.
  - _Ví dụ:_ `CalculateSubnet()`, `ParseIpAddress()`, `ConvertIntToIp()`.
- **Xử lý sự kiện Giao diện (Event Handlers):** Đặt tên theo cấu trúc `ControlName_EventName`.
  - _Ví dụ:_ `BtnCalculate_Click`, `TxtInput_TextChanged`, `MainWindow_Loaded`.

### 5. Điều khiển Giao diện XAML (UI Controls)

Mọi control trong file XAML cần đặt `x:Name` có **Tiền tố viết tắt (Prefix)** thể hiện loại control + **PascalCase** mô tả mục đích:

| Loại Control            | Tiền tố       | Ví dụ                       |
| :---------------------- | :------------ | :-------------------------- |
| **TextBox**             | `txt`         | `txtIpAddress`, `txtResult` |
| **Button**              | `btn`         | `btnCalculate`, `btnClear`  |
| **TextBlock / Label**   | `lbl`         | `lblTitle`, `lblStatus`     |
| **ComboBox**            | `cbo`         | `cboSubnetMask`             |
| **CheckBox**            | `chk`         | `chkEnableLogging`          |
| **DataGrid / ListView** | `dg` / `lst`  | `dgHostList`, `lstHistory`  |
| **Grid / StackPanel**   | `grd` / `pnl` | `grdMainLayout`, `pnlInput` |

---

## II. QUY TẮC GHI CHÚ CODE (COMMENTING RULES)

Ghi chú code nhằm giải thích **"TẠI SAO"** và **"LOGIC XỬ LÝ NHƯ THẾ NÀO"**, không lặp lại những gì code đã thể hiện rõ.

### 1. Quy tắc Chia Cụm Lệnh (Block Commenting)

- Trong các hàm có logic dài hoặc phức tạp (như tính toán Bitwise), phải phân chia code thành các **Cụm lệnh (Logic Blocks)**.
- Mỗi cụm lệnh bắt đầu bằng một dòng comment ngắn gọn bằng tiếng Việt ghi rõ chức năng của cụm đó.

**Cấu trúc mẫu:**

```csharp
private void CalculateSubnetLogic()
{
    // Cụm 1: Kiểm tra và làm sạch dữ liệu đầu vào
    string input = txtInput.Text.Trim();

    // Cụm 2: Chuyển đổi chuỗi IP thành số nguyên 32-bit (UInt32)
    uint ipInt = ConvertIpToUint(input);

    // Cụm 3: Tính toán Subnet Mask và Broadcast bằng phép toán Bitwise
    uint maskInt = 0xFFFFFFFF << (32 - cidr);
    uint broadcastInt = ipInt | ~maskInt;

    // Cụm 4: Hiển thị kết quả ra màn hình giao diện
    txtResult.Text = $"Broadcast: {ConvertUintToIp(broadcastInt)}";
}
```

### 2. Quy tắc Ghi chú XML (XML Documentation Comments)

Áp dụng cho tất cả các `Class`, `Interface`, và `Method` (Hàm) công khai để hỗ trợ nhắc lệnh (IntelliSense) trong VS Code / Visual Studio.

- Sử dụng cú pháp `///` ngay phía trên định nghĩa Hàm/Class.
- Mô tả ngắn gọn chức năng, các tham số đầu vào (`<param>`), và giá trị trả về (`<returns>`).

**Ví dụ mẫu:**

```csharp
/// <summary>
/// Thực hiện tính toán các thông số Subnet từ địa chỉ IP và số bit CIDR.
/// </summary>
/// <param name="ipAddress">Chuỗi địa chỉ IPv4 (VD: "192.168.1.1")</param>
/// <param name="cidr">Độ dài Subnet Mask từ 0 đến 32</param>
/// <returns>Đối tượng SubnetInfo chứa chi tiết Network, Broadcast, Host Range</returns>
public SubnetInfo CalculateSubnet(string ipAddress, int cidr)
{
    // Logic xử lý...
}
```

### 3. Quy tắc Ghi chú Sửa lỗi & Việc cần làm (TODO / FIX)

Sử dụng các từ khóa chuẩn để đánh dấu vị trí code cần tối ưu hoặc hoàn thiện trong tương lai:

- `// TODO:` Đánh dấu tính năng chưa hoàn thiện hoặc cần làm tiếp.
- `// FIXME:` Đánh dấu đoạn code đang có lỗi hoặc xử lý tạm thời cần viết lại.

**Ví dụ:**

```csharp
// TODO: Bổ sung hỗ trợ tính toán cho định dạng IPv6
// FIXME: Xử lý ngoại lệ khi người dùng nhập dải CIDR /31 và /32
```

---

## 4. Quy tắc Phát triển & Thực thi Mã nguồn (Bổ sung)

1. **Ưu tiên Hướng dẫn Từng bước (Step-by-Step Guidance):**
   - Khi phát triển tính năng mới, tuyệt đối không cung cấp mã nguồn nguyên khối (mã giả lập/mock code hoàn chỉnh) để copy-paste.
   - Phải chia nhỏ quá trình thành các bước thực hiện tuần tự, hướng dẫn người dùng tự tay viết từng phần, giải thích rõ bản chất logic của từng dòng lệnh.
2. **Dữ liệu Thực tế & Nghiêm ngặt (No Mock Data):**
   - Tất cả các module xử lý hệ thống, mạng (Ping, Scan, Subnet) phải kết nối và thao tác với dữ liệu thực tế của hệ thống/mạng (IP thật, gói tin ICMP thật), không sử dụng dữ liệu giả định hay dữ liệu tĩnh (hardcode).
3. **Xử lý Bất đồng bộ Giao diện (UI Performance & Async/Await):**
   - Các tác vụ tiêu tốn thời gian (như quét mạng, kết nối socket, gọi API) bắt buộc phải sử dụng lập trình bất đồng bộ (`async`/`await`, `Task`) để tuyệt đối không làm đóng băng giao diện (UI Freeze) của ứng dụng WPF.
