# PROJECT_CONTEXT: NetworkTools

## 1. Tổng quan dự án

- **Tên dự án:** NetworkTools
- **Công nghệ chính:** .NET (WPF / C#), XAML, Visual Studio Code.
- **Mục tiêu:** Xây dựng bộ công cụ desktop phục vụ cho Kỹ sư hạ tầng, Quản trị hệ thống (SysAdmin) và Lập trình viên mạng, giải quyết các bài toán tính toán IP, Subnet, phân tích và quản lý mạng LAN thực tế.

---

## 2. Cấu trúc thư mục (Folder Structure)

Dự án được tổ chức theo mô hình phân tách rõ ràng giữa giao diện (UI) và logic xử lý (Core/Service):

```text
NetworkTools/
│
├── .git/                  # Thư mục quản lý phiên bản Git
├── .gitignore             # Các file/thư mục bị bỏ qua bởi Git
├── NetworkTools.csproj    # File cấu hình dự án .NET
├── App.xaml               # Khởi chạy ứng dụng WPF
├── App.xaml.cs            # Logic khởi chạy ứng dụng
│
├── Views/                 # Chứa các cửa sổ giao diện XAML (UI)
│   ├── MainWindow.xaml    # Cửa sổ chính của ứng dụng
│   └── MainWindow.xaml.cs # Code-behind của giao diện chính
│
├── Models/                # Chứa các cấu trúc dữ liệu, đối tượng đối tượng (Data Models)
│   └── SubnetInfo.cs      # (Ví dụ) Đối tượng lưu trữ thông tin Subnet
│
├── Services/              # Chứa các logic tính toán, xử lý thuật toán cốt lõi
│   └── NetworkCalculator.cs # (Ví dụ) Các hàm xử lý bitwise, tính toán mạng
│
└── Assets/                # Tài nguyên tĩnh (Icons, hình ảnh, style chung nếu có)
```
