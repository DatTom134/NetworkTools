using System;
using System.Windows;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    // Khởi tạo Service một lần để tái sử dụng trong cửa sổ.
    private readonly NetworkCalculator _networkCalculator = new();

    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Xử lý sự kiện khi người dùng nhấn nút "Tính toán".
    /// </summary>
    private void BtnCalculate_Click(object sender, RoutedEventArgs e)
    {
        // Cụm 1: Lấy dữ liệu IP/CIDR từ ô nhập hiện có, ví dụ 192.168.1.10/24.
        string input = txtIpAddress.Text.Trim();
        string[] parts = input.Split('/');

        if (parts.Length != 2 ||
            string.IsNullOrWhiteSpace(parts[0]) ||
            !int.TryParse(parts[1], out int cidr))
        {
            MessageBox.Show(
                "Vui lòng nhập theo định dạng IPv4/CIDR, ví dụ: 192.168.1.10/24.",
                "Dữ liệu không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            // Cụm 2: Gọi Service để thực hiện toàn bộ thuật toán tính Subnet.
            var result = _networkCalculator.CalculateSubnet(parts[0].Trim(), cidr);

            // Cụm 3: Chỉ hiển thị kết quả; không xử lý bitwise tại giao diện.
            txtResult.Text =
                $"IP Address:       {result.IpAddress}/{result.Cidr}\n" +
                $"Subnet Mask:      {result.SubnetMask}\n" +
                $"Wildcard:         {result.WildcardMask}\n" +
                $"Network:          {result.NetworkAddress}\n" +
                $"Broadcast:        {result.BroadcastAddress}\n" +
                $"First Host:       {result.FirstHost}\n" +
                $"Last Host:        {result.LastHost}\n" +
                $"Total Addresses:  {result.TotalAddresses:N0}\n" +
                $"Usable Hosts:     {result.UsableHosts:N0}";
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(
                ex.Message,
                "Dữ liệu không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
