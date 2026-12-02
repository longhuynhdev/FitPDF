using ImageMerger.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>
/// Dialog hiện mã QR để điện thoại gửi ảnh lên. Server chỉ chạy trong lúc dialog đang mở.
/// </summary>
public sealed partial class PhoneReceiveDialog : ContentDialog
{
    public PhoneReceiveDialog(PhoneReceiveViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // Opened/Closed: sự kiện của ContentDialog khi hiện xong và khi đã đóng hẳn.
        Opened += async (_, _) => await ViewModel.StartAsync();
        Closed += async (_, _) => await ViewModel.StopAsync();
    }

    public PhoneReceiveViewModel ViewModel { get; }
}
