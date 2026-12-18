using ImageMerger.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ImageMerger.Views;

public sealed partial class SettingsDialog : ContentDialog
{
    public SettingsDialog(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }
}
