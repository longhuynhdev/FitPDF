using ImageMerger.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

/// <summary>
/// QR dialog for phone uploads. Starts the server on open and auto-closes when the first file arrives;
/// closing the dialog leaves the server running.
/// </summary>
public sealed partial class PhoneReceiveDialog : ContentDialog
{
    public PhoneReceiveDialog(PhoneReceiveViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // Unsubscribe on Closed so ViewModel does not retain closed dialog instances.
        Opened += async (_, _) =>
        {
            ViewModel.FileArrived += OnFileArrived;
            await ViewModel.StartAsync();
        };
        Closed += (_, _) => ViewModel.FileArrived -= OnFileArrived;
    }

    public PhoneReceiveViewModel ViewModel { get; }

    private void OnFileArrived(object? sender, EventArgs e) => Hide();
}
