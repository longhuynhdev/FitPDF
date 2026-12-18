using System.Collections.Specialized;
using ImageMerger.Helpers;
using ImageMerger.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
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
        // handledEventsToo: the row's own ContextFlyout marks the event handled before it reaches the root.
        RootGrid.AddHandler(ContextRequestedEvent, new TypedEventHandler<UIElement, ContextRequestedEventArgs>(OnContextRequested), handledEventsToo: true);
    }

    public MainViewModel ViewModel { get; private set; } = null!;

    private ScrollViewer? _pageListScroller;
    private ImageItemViewModel? _draggedItem;
    private int? _pasteInsertIndex;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // The page is cached (NavigationCacheMode), so coming back from Settings must not subscribe twice.
        if (e.NavigationMode == NavigationMode.Back) return;

        ViewModel = (MainViewModel)e.Parameter;
        ViewModel.ItemMoved += OnItemMoved;
        ViewModel.Items.CollectionChanged += OnItemsChanged;
    }

    private void OnItemMoved(ImageItemViewModel item, MoveTarget target)
    {
        if (!TryKeepRowUnderPointer(item, target)) PageList.ScrollIntoView(item);
        FlashRow(item);
    }

    private void OnPageListDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        _draggedItem = e.Items.FirstOrDefault() as ImageItemViewModel;
    }

    // DragItemsCompleted is never raised for an in-list reorder here, so detect the drop by the
    // dragged item being re-inserted (ListView reorders with Remove + Insert).
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add
            || _draggedItem is not { } item
            || e.NewItems?.Contains(item) != true)
        {
            return;
        }

        _draggedItem = null;
        FlashRowAfterDrop(item);
    }

    // No scroll: the row lands under the pointer. ListView keeps a dropped row dimmed for a moment
    // after the drop, which would hide most of the flash, so start it once the row is opaque again.
    private async void FlashRowAfterDrop(ImageItemViewModel item)
    {
        await Task.Delay(DropSettleDelay);
        FlashRow(item);
    }

    private static readonly TimeSpan DropSettleDelay = TimeSpan.FromMilliseconds(400);

    private void FlashRow(ImageItemViewModel item)
    {
        // Moves can recreate the row; force layout so its container exists before flashing it.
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
        e.DragUIOverride.Caption = Localizer.Get("Main_DropCaption");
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
            RevealAdded(ViewModel.AddFiles(storageItems.Select(item => item.Path).ToList(), insertIndex: insertIndex));
        }
        catch (Exception)
        {
            // The drag data belongs to the source app (Explorer, a browser, a zip viewer) and can fail to deliver.
            ViewModel.ShowDropFailed();
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OnPasteInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        // Page accelerators can still fire while a dialog is open; pasting behind it would go unnoticed.
        if (ViewModel.Export.IsExporting || IsDialogOpen()) return;

        args.Handled = true;
        RevealAdded(await ViewModel.PasteAsync());
    }

    // Paste lands right after the row the menu was opened on (mouse or Shift+F10); anywhere else it appends.
    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args) =>
        _pasteInsertIndex = (args.OriginalSource as FrameworkElement)?.DataContext is ImageItemViewModel item
            ? ViewModel.Items.IndexOf(item) + 1
            : null;

    private async void OnPasteMenuClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Export.IsExporting) return;
        RevealAdded(await ViewModel.PasteAsync(_pasteInsertIndex));
    }

    private bool IsDialogOpen() =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(popup => popup.Child is ContentDialog);

    private void RevealAdded(IReadOnlyList<ImageItemViewModel> added)
    {
        if (added.Count == 0) return;

        // New items may be appended at the end, which may be off screen.
        PageList.ScrollIntoView(added[^1]);
        foreach (var item in added) FlashRow(item);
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
            Title = Localizer.Get("Main_ClearAllTitle"),
            Content = Localizer.Get("Main_ClearAllMessage"),
            PrimaryButtonText = Localizer.Get("Main_ClearAllConfirm"),
            CloseButtonText = Localizer.Get("Common_Cancel"),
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

    private async void OnReportExportErrorClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Export.CreateErrorReport() is not ErrorReportViewModel report) return;

        var dialog = new ErrorReportDialog(report)
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
        };
        await dialog.ShowAsync();
        ViewModel.Export.OnErrorReportClosed(report);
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

    // Long page ranges do not fit the resting box. While editing it widens leftwards over the label
    // and file name; the negative margin keeps its layout width, so the row does not reflow.
    private void OnPageRangeBoxGotFocus(object sender, RoutedEventArgs e) =>
        SetPageRangeBoxWidth(sender, (double)Application.Current.Resources["McoPageRangeBoxEditingWidth"]);

    private void OnPageRangeBoxLostFocus(object sender, RoutedEventArgs e) =>
        SetPageRangeBoxWidth(sender, (double)Application.Current.Resources["McoPageRangeBoxWidth"]);

    private static void SetPageRangeBoxWidth(object sender, double width)
    {
        if (sender is not TextBox { Parent: Border host }) return;

        double restingWidth = (double)Application.Current.Resources["McoPageRangeBoxWidth"];
        host.Width = width;
        host.Margin = new Thickness(restingWidth - width, 0, 0, 0);
    }

    private async void OnThumbnailClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ImageItemViewModel item }) return;

        var dialog = new ZoomDialog(ViewModel.CreateZoom(item))
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
        };
        await dialog.ShowAsync();
    }

    private void OnFileNameGotFocus(object sender, RoutedEventArgs e) => FileNameUnderline.Height = 3;

    private void OnFileNameLostFocus(object sender, RoutedEventArgs e) => FileNameUnderline.Height = 2;

    // Set from ItemClick, not a TwoWay SelectedItem: re-clicking the current folder must still close the flyout.
    private void OnSaveFolderItemClick(object sender, ItemClickEventArgs e)
    {
        ViewModel.Export.SelectedSaveFolder = (SaveFolderOption)e.ClickedItem;
        SaveFolderFlyout.Hide();
    }

    private void OnRemoveSaveFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SaveFolderOption folder }) ViewModel.Export.RemoveSaveFolder(folder);
    }

    // Close first so the folder picker does not open on top of the flyout.
    private void OnChooseSaveFolderClick(object sender, RoutedEventArgs e) => SaveFolderFlyout.Hide();
}
