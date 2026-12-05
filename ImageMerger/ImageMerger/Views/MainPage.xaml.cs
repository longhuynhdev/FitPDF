using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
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

    private ScrollViewer? _pageListScroller;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = (MainViewModel)e.Parameter;
        ViewModel.ItemMoved += OnItemMoved;
    }

    private void OnItemMoved(ImageItemViewModel item, MoveTarget target)
    {
        if (!TryKeepRowUnderPointer(item, target)) PageList.ScrollIntoView(item);

        // Top/Bottom moves recreate the row; force layout so its container exists before flashing it.
        PageList.UpdateLayout();
        if (PageList.ContainerFromItem(item) is ListViewItem { ContentTemplateRoot: FrameworkElement row }
            && row.FindName("MoveHighlight") is UIElement highlight)
        {
            PlayMoveHighlight(highlight);
        }
    }

    // Scrolls one row against a Lên/Xuống move so the moved row stays where it was on screen and
    // a repeated click hits the same item. Skipped when the list cannot scroll a full row that way,
    // because a partial scroll would leave the pointer between the row's buttons.
    private bool TryKeepRowUnderPointer(ImageItemViewModel item, MoveTarget target)
    {
        if (target is not (MoveTarget.Up or MoveTarget.Down)) return false;

        _pageListScroller ??= FindDescendant<ScrollViewer>(PageList);
        if (_pageListScroller is not ScrollViewer scroller
            || PageList.ContainerFromItem(item) is not FrameworkElement row)
        {
            return false;
        }

        // Layout has not run since the move, so this is still where the row sits on screen.
        double top = row.TransformToVisual(scroller).TransformPoint(default).Y;
        if (top < 0 || top + row.ActualHeight > scroller.ViewportHeight) return false;

        double offset = scroller.VerticalOffset + (target == MoveTarget.Up ? -row.ActualHeight : row.ActualHeight);
        const double Tolerance = 0.5;
        if (offset < -Tolerance || offset > scroller.ScrollableHeight + Tolerance) return false;

        return scroller.ChangeView(null, Math.Clamp(offset, 0, scroller.ScrollableHeight), null, disableAnimation: false);
    }

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is T nested) return nested;
        }
        return null;
    }

    private static void PlayMoveHighlight(UIElement highlight)
    {
        var fade = new DoubleAnimation
        {
            From = 1,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(1000),
            // EaseIn keeps the flash bright at first so the eye can catch where the row landed.
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };
        Storyboard.SetTarget(fade, highlight);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));

        var storyboard = new Storyboard();
        storyboard.Children.Add(fade);
        storyboard.Begin();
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
            RequestedTheme = ActualTheme,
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
        // Dialogs live in the popup layer, so they don't inherit the page's RequestedTheme.
        var dialog = new PhoneReceiveDialog(ViewModel.PhoneReceive)
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
        };
        await dialog.ShowAsync();
    }

    private async void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        var dialog = new PreviewDialog(ViewModel.CreatePreview())
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
        };
        await dialog.ShowAsync();
    }

    private void OnFileNameGotFocus(object sender, RoutedEventArgs e) => FileNameUnderline.Height = 3;

    private void OnFileNameLostFocus(object sender, RoutedEventArgs e) => FileNameUnderline.Height = 2;
}
