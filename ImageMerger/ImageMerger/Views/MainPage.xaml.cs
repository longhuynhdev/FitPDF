using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace ImageMerger.Views;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        InitializeComponent();

        // Use handledEventsToo so Explorer drops still work when ListView handles drag events for reordering.
        RootGrid.AddHandler(DragOverEvent, new DragEventHandler(OnFilesDragOver), handledEventsToo: true);
        RootGrid.AddHandler(DropEvent, new DragEventHandler(OnFilesDrop), handledEventsToo: true);
    }

    public MainViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = (MainViewModel)e.Parameter;
    }

    private void OnFilesDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems) || ViewModel.Export.IsExporting) return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Thêm vào danh sách";
    }

    private async void OnFilesDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems) || ViewModel.Export.IsExporting) return;

        // Compute drop position before awaiting; drag coordinates become invalid afterward.
        int? insertIndex = GetDropInsertIndex(e);

        var deferral = e.GetDeferral();
        try
        {
            IReadOnlyList<IStorageItem> storageItems = await e.DataView.GetStorageItemsAsync();
            ViewModel.AddFiles(storageItems.Select(item => item.Path).ToList(), insertIndex: insertIndex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    // Returns insertion index over PageList, or null if dropped outside (append to end).
    private int? GetDropInsertIndex(DragEventArgs e)
    {
        var position = e.GetPosition(PageList);
        if (position.X < 0 || position.Y < 0 ||
            position.X > PageList.ActualWidth || position.Y > PageList.ActualHeight)
        {
            return null;
        }

        for (int i = 0; i < ViewModel.Items.Count; i++)
        {
            if (PageList.ContainerFromIndex(i) is not FrameworkElement container) continue;

            double top = container.TransformToVisual(PageList).TransformPoint(default).Y;
            if (position.Y < top + container.ActualHeight / 2) return i;
        }

        return ViewModel.Items.Count;
    }

    private async void OnClearAllClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Xoá tất cả khỏi danh sách?",
            Content = "Tất cả ảnh và file PDF sẽ bị xoá khỏi danh sách. File gốc trên máy không bị ảnh hưởng.",
            PrimaryButtonText = "Xoá tất cả",
            CloseButtonText = "Huỷ",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.ClearAllCommand.Execute(null);
        }
    }

    private async void OnPhoneReceiveClick(object sender, RoutedEventArgs e)
    {
        var dialog = new PhoneReceiveDialog(ViewModel.PhoneReceive) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }

    private void OnFileNameGotFocus(object sender, RoutedEventArgs e) => FileNameUnderline.Height = 3;

    private void OnFileNameLostFocus(object sender, RoutedEventArgs e) => FileNameUnderline.Height = 2;
}
