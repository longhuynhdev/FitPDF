using ImageMerger.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>
/// Dialog hiện mã QR để điện thoại gửi ảnh lên. Mở dialog thì bật server (nếu chưa chạy);
/// đóng dialog thì server vẫn chạy, để điện thoại gửi thêm ảnh lúc nào cũng được.
/// Dialog tự đóng khi ảnh đầu tiên tới, để người dùng thấy ảnh hiện dần trong danh sách.
/// </summary>
public sealed partial class PhoneReceiveDialog : ContentDialog
{
    public PhoneReceiveDialog(PhoneReceiveViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // Opened/Closed: sự kiện của ContentDialog khi hiện xong và khi đã đóng hẳn.
        // Chỉ nghe FileArrived trong lúc dialog mở, và luôn huỷ đăng ký khi đóng để không giữ dialog cũ trong bộ nhớ.
        Opened += async (_, _) =>
        {
            ViewModel.FileArrived += OnFileArrived;
            await ViewModel.StartAsync();
        };
        Closed += (_, _) => ViewModel.FileArrived -= OnFileArrived;
    }

    public PhoneReceiveViewModel ViewModel { get; }

    /// <summary>Hide(): đóng dialog bằng code, giống như người dùng bấm nút đóng.</summary>
    private void OnFileArrived(object? sender, EventArgs e) => Hide();
}
