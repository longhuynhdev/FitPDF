using ImageMerger.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace ImageMerger.Views;

/// <summary>
/// Crop frame laid over an image of the same size. Works in fractions of its own size, so it stays correct
/// when the window is resized. Hit-testing is done here rather than per handle, so the grab area can be
/// larger than the drawn handle.
/// </summary>
public sealed partial class CropOverlay : UserControl
{
    // Grab distance around the frame line and handles, in DIPs.
    private const double GrabTolerance = 14;

    // Smallest frame in DIPs, so it cannot collapse under the handles.
    private const double MinFrameSize = 40;

    // Arrow keys move or resize by this fraction of the image.
    private const double KeyStep = 0.01;

    [Flags]
    private enum Grip
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        Move = 16,
    }

    private readonly Border[] _handles = new Border[8];
    private CropRect _crop = CropRect.Full;
    private Grip _dragGrip;
    private Point _dragStart;
    private Rect _dragStartRect;

    public CropOverlay()
    {
        InitializeComponent();

        var style = (Style)Resources["CropHandleStyle"];
        for (int i = 0; i < _handles.Length; i++)
        {
            _handles[i] = new Border { Style = style };
            Root.Children.Add(_handles[i]);
        }

        SizeChanged += (_, _) => UpdateVisuals();
    }

    /// <summary>Current frame as fractions of the image.</summary>
    public CropRect Crop
    {
        get => _crop;
        set
        {
            _crop = value;
            UpdateVisuals();
        }
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        Point position = e.GetCurrentPoint(this).Position;
        Grip grip = HitTest(position);
        if (grip == Grip.None) return;

        Focus(FocusState.Pointer);
        _dragGrip = grip;
        _dragStart = position;
        _dragStartRect = ToDisplay(_crop);
        CapturePointer(e.Pointer);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        Point position = e.GetCurrentPoint(this).Position;
        if (_dragGrip == Grip.None)
        {
            ProtectedCursor = InputSystemCursor.Create(CursorFor(HitTest(position)));
            return;
        }

        Rect rect = Drag(_dragStartRect, _dragGrip, position.X - _dragStart.X, position.Y - _dragStart.Y);
        Crop = ToFraction(rect);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e) => EndDrag(e);

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e) => EndDrag(e);

    private void EndDrag(PointerRoutedEventArgs e)
    {
        if (_dragGrip == Grip.None) return;

        _dragGrip = Grip.None;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    // Arrows move the frame; Shift+arrows move its right/bottom edge to resize.
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        (double dx, double dy) = e.Key switch
        {
            VirtualKey.Left => (-KeyStep, 0.0),
            VirtualKey.Right => (KeyStep, 0.0),
            VirtualKey.Up => (0.0, -KeyStep),
            VirtualKey.Down => (0.0, KeyStep),
            _ => (0.0, 0.0),
        };
        if (dx == 0 && dy == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;

        bool resize = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        Grip grip = resize ? Grip.Right | Grip.Bottom : Grip.Move;
        Crop = ToFraction(Drag(ToDisplay(_crop), grip, dx * ActualWidth, dy * ActualHeight));
        e.Handled = true;
    }

    private Rect Drag(Rect start, Grip grip, double dx, double dy)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        double min = Math.Min(MinFrameSize, Math.Min(width, height));

        if (grip == Grip.Move)
        {
            double x = Math.Clamp(start.X + dx, 0, width - start.Width);
            double y = Math.Clamp(start.Y + dy, 0, height - start.Height);
            return new Rect(x, y, start.Width, start.Height);
        }

        double left = start.Left, top = start.Top, right = start.Right, bottom = start.Bottom;
        if (grip.HasFlag(Grip.Left)) left = Math.Clamp(left + dx, 0, right - min);
        if (grip.HasFlag(Grip.Right)) right = Math.Clamp(right + dx, left + min, width);
        if (grip.HasFlag(Grip.Top)) top = Math.Clamp(top + dy, 0, bottom - min);
        if (grip.HasFlag(Grip.Bottom)) bottom = Math.Clamp(bottom + dy, top + min, height);
        return new Rect(left, top, right - left, bottom - top);
    }

    private Grip HitTest(Point p)
    {
        Rect r = ToDisplay(_crop);
        double t = GrabTolerance;
        bool withinY = p.Y >= r.Top - t && p.Y <= r.Bottom + t;
        bool withinX = p.X >= r.Left - t && p.X <= r.Right + t;

        Grip grip = Grip.None;
        if (withinY && Math.Abs(p.X - r.Left) <= t) grip |= Grip.Left;
        else if (withinY && Math.Abs(p.X - r.Right) <= t) grip |= Grip.Right;
        if (withinX && Math.Abs(p.Y - r.Top) <= t) grip |= Grip.Top;
        else if (withinX && Math.Abs(p.Y - r.Bottom) <= t) grip |= Grip.Bottom;

        if (grip == Grip.None && r.Contains(p)) grip = Grip.Move;
        return grip;
    }

    private static InputSystemCursorShape CursorFor(Grip grip) => grip switch
    {
        Grip.Move => InputSystemCursorShape.SizeAll,
        Grip.Left or Grip.Right => InputSystemCursorShape.SizeWestEast,
        Grip.Top or Grip.Bottom => InputSystemCursorShape.SizeNorthSouth,
        Grip.Left | Grip.Top or Grip.Right | Grip.Bottom => InputSystemCursorShape.SizeNorthwestSoutheast,
        Grip.Right | Grip.Top or Grip.Left | Grip.Bottom => InputSystemCursorShape.SizeNortheastSouthwest,
        _ => InputSystemCursorShape.Arrow,
    };

    private Rect ToDisplay(CropRect c) =>
        new(c.X * ActualWidth, c.Y * ActualHeight, c.Width * ActualWidth, c.Height * ActualHeight);

    private CropRect ToFraction(Rect r) =>
        ActualWidth <= 0 || ActualHeight <= 0
            ? _crop
            : new CropRect(r.X / ActualWidth, r.Y / ActualHeight, r.Width / ActualWidth, r.Height / ActualHeight);

    private void UpdateVisuals()
    {
        Rect r = ToDisplay(_crop);
        OuterGeometry.Rect = new Rect(0, 0, ActualWidth, ActualHeight);
        InnerGeometry.Rect = r;

        Canvas.SetLeft(Frame, r.X);
        Canvas.SetTop(Frame, r.Y);
        Frame.Width = r.Width;
        Frame.Height = r.Height;

        double midX = r.X + r.Width / 2;
        double midY = r.Y + r.Height / 2;
        Point[] centers =
        [
            new(r.Left, r.Top), new(midX, r.Top), new(r.Right, r.Top), new(r.Right, midY),
            new(r.Right, r.Bottom), new(midX, r.Bottom), new(r.Left, r.Bottom), new(r.Left, midY),
        ];
        for (int i = 0; i < _handles.Length; i++)
        {
            Border handle = _handles[i];
            Canvas.SetLeft(handle, centers[i].X - handle.Width / 2);
            Canvas.SetTop(handle, centers[i].Y - handle.Height / 2);
        }
    }
}
