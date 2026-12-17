using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Prisma.App.Interop;

namespace Prisma.App.Capture;

public enum OverlayMode { Color, Text }

public sealed record OverlayResult(ScreenCapture Capture, Int32Rect Region, int PixelX, int PixelY, ModifierKeys Modifiers);

/// <summary>
/// Congela la pantalla y muestra una ventana por monitor encima de todo. La usan el
/// selector de color (lupa) y el extractor de texto (selección rectangular).
/// </summary>
public sealed class OverlaySession
{
    private static OverlaySession? _active;
    private readonly TaskCompletionSource<OverlayResult?> _tcs = new();
    private readonly List<OverlayWindow> _windows = new();

    public static bool IsActive => _active is not null;

    public static Task<OverlayResult?> RunAsync(OverlayMode mode)
    {
        if (_active is not null) return Task.FromResult<OverlayResult?>(null);
        var session = new OverlaySession();
        _active = session;
        try { session.Open(mode); }
        catch (Exception ex)
        {
            // Sin esto, _active quedaba ocupado y el selector y el OCR no volvían a abrir hasta reiniciar.
            Prisma.Core.Diagnostics.Log.Error("No se pudo abrir la captura de pantalla", ex);
            session.Complete(null);
            App.Services?.Osd.ShowMessage("\uE7BA", L.T("No se pudo capturar la pantalla"));
        }
        return session._tcs.Task;
    }

    private void Open(OverlayMode mode)
    {
        var capture = ScreenCapture.CaptureVirtualScreen();
        Native.GetCursorPos(out var cursor);

        foreach (var hmon in Native.GetMonitors())
        {
            var rect = Native.GetMonitorInfo(hmon).rcMonitor;
            var w = new OverlayWindow(this, capture, rect, mode);
            _windows.Add(w);
            w.Show();
            if (rect.Contains(cursor.X, cursor.Y)) w.Activate();
        }
    }

    internal void Complete(OverlayResult? result)
    {
        if (_active != this) return;
        _active = null;
        foreach (var w in _windows.ToList())
        {
            try { w.Close(); }
            catch (InvalidOperationException) { } // ya se estaba cerrando
        }
        _windows.Clear();
        _tcs.TrySetResult(result);
    }
}

internal sealed class OverlayWindow : Window
{
    private readonly OverlaySession _session;
    private readonly ScreenCapture _capture;
    private readonly Native.RECT _rect;
    private readonly OverlayMode _mode;
    private readonly Grid _root = new();

    // texto
    private Point? _dragStart;
    private readonly System.Windows.Shapes.Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), IsHitTestVisible = false };
    private readonly Rectangle _selection = new()
    {
        Stroke = Brushes.White, StrokeThickness = 1.5, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };
    private readonly Border _sizeLabel = Pill("");

    // color
    private const double LensSize = 148;
    private int _zoomPixels = 11;
    private readonly Canvas _canvas = new() { IsHitTestVisible = false };
    private readonly Image _lens = new() { Stretch = Stretch.Fill };
    private readonly Border _lensBorder;
    private readonly Border _colorLabel = Pill("");
    private readonly Border _swatch = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 8, 0) };

    public OverlayWindow(OverlaySession session, ScreenCapture capture, Native.RECT rect, OverlayMode mode)
    {
        _session = session;
        _capture = capture;
        _rect = rect;
        _mode = mode;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        ShowActivated = false;
        Left = -32000; // se posiciona en píxeles físicos en SourceInitialized
        Top = -32000;
        Width = 100;
        Height = 100;
        Cursor = mode == OverlayMode.Text ? Cursors.Cross : Cursors.None;
        Content = _root;

        _root.Children.Add(new Image { Source = capture.Crop(new Int32Rect(rect.Left, rect.Top, rect.Width, rect.Height)), Stretch = Stretch.Fill });

        RenderOptions.SetBitmapScalingMode(_lens, BitmapScalingMode.NearestNeighbor);
        _lensBorder = new Border
        {
            Width = LensSize, Height = LensSize, CornerRadius = new CornerRadius(LensSize / 2),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(3), ClipToBounds = true,
            Child = new Grid
            {
                Children =
                {
                    _lens,
                    new Rectangle { Width = LensSize / 11, Height = LensSize / 11, Stroke = Brushes.White, StrokeThickness = 1.5,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                },
            },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55 },
        };
        _lens.Clip = new EllipseGeometry(new Point(LensSize / 2 - 3, LensSize / 2 - 3), LensSize / 2 - 3, LensSize / 2 - 3);

        if (mode == OverlayMode.Text)
        {
            _root.Children.Add(_dim);
            _root.Children.Add(_selection);
            _canvas.Children.Add(_sizeLabel);
            _sizeLabel.Visibility = Visibility.Collapsed;
            _root.Children.Add(_canvas);
            AddHint(L.T("Arrastrá para extraer texto   ·   Shift: una sola línea   ·   Esc: cancelar"));
        }
        else
        {
            ((StackPanel)_colorLabel.Child).Children.Insert(0, _swatch);
            _canvas.Children.Add(_lensBorder);
            _canvas.Children.Add(_colorLabel);
            _canvas.Visibility = Visibility.Collapsed;
            _root.Children.Add(_canvas);
            AddHint(L.T("Clic o Enter: copiar color   ·   Flechas: mover de a un píxel   ·   Rueda: zoom   ·   Esc: cancelar"));
        }

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            PlacePhysical(hwnd);
        };
        Loaded += (_, _) => UpdateDim();
        SizeChanged += (_, _) => UpdateDim();
    }

    private static Border Pill(string text) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1E)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(10, 6, 10, 6),
        IsHitTestVisible = false,
        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 12.5, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), VerticalAlignment = VerticalAlignment.Center } },
        },
    };

    private static void SetPillText(Border pill, string text) =>
        ((StackPanel)pill.Child).Children.OfType<TextBlock>().First().Text = text;

    private void AddHint(string text)
    {
        var hint = Pill(text);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.Margin = new Thickness(0, 28, 0, 0);
        _root.Children.Add(hint);
    }

    private void PlacePhysical(IntPtr hwnd) =>
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _rect.Left, _rect.Top, _rect.Width, _rect.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WPF redimensiona al cambiar de DPI; volvemos a fijar el rectángulo exacto del monitor.
        if (msg == Native.WM_DPICHANGED)
            Dispatcher.BeginInvoke(() => PlacePhysical(hwnd));
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------------ coordenadas

    private (int X, int Y) ToScreenPixel(Point p)
    {
        var w = Math.Max(1, _root.ActualWidth);
        var h = Math.Max(1, _root.ActualHeight);
        var x = _rect.Left + (int)Math.Floor(p.X / w * _rect.Width);
        var y = _rect.Top + (int)Math.Floor(p.Y / h * _rect.Height);
        return (Math.Clamp(x, _rect.Left, _rect.Right - 1), Math.Clamp(y, _rect.Top, _rect.Bottom - 1));
    }

    // ------------------------------------------------------------------ input

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) _session.Complete(null);
        else if (_mode == OverlayMode.Color && MoveByKey(e.Key)) e.Handled = true;
        else if (_mode == OverlayMode.Color && e.Key is Key.Enter or Key.Space && Native.GetCursorPos(out var c))
            _session.Complete(new OverlayResult(_capture, new Int32Rect(c.X, c.Y, 1, 1), c.X, c.Y, Keyboard.Modifiers));
        base.OnKeyDown(e);
    }

    /// <summary>Flechas: mueven el cursor (y la lupa) de a un píxel; con Shift, de a diez. Enter copia.</summary>
    private static bool MoveByKey(Key key)
    {
        var (dx, dy) = key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        if ((dx, dy) == (0, 0) || !Native.GetCursorPos(out var c)) return false;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        Native.SetCursorPos(c.X + dx * step, c.Y + dy * step);
        return true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => _session.Complete(null);

    // Si la ventana se cierra por otro camino (Alt+F4, explorer), la sesión termina igual.
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _session.Complete(null);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        Activate();
        if (_mode == OverlayMode.Color) _canvas.Visibility = Visibility.Visible;
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_mode == OverlayMode.Color) _canvas.Visibility = Visibility.Collapsed;
        base.OnMouseLeave(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_mode != OverlayMode.Color) return;
        _zoomPixels = Math.Clamp(_zoomPixels + (e.Delta > 0 ? -2 : 2), 5, 31);
        UpdateLens(e.GetPosition(_root));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_mode == OverlayMode.Text)
        {
            _dragStart = e.GetPosition(_root);
            CaptureMouse();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(_root);
        if (_mode == OverlayMode.Color) { UpdateLens(p); return; }
        if (_dragStart is not { } start) return;

        var r = new Rect(start, p);
        _selection.Visibility = Visibility.Visible;
        _selection.Margin = new Thickness(r.X, r.Y, 0, 0);
        _selection.Width = r.Width;
        _selection.Height = r.Height;
        UpdateDim(r);

        var (x1, y1) = ToScreenPixel(r.TopLeft);
        var (x2, y2) = ToScreenPixel(r.BottomRight);
        SetPillText(_sizeLabel, $"{x2 - x1} × {y2 - y1}");
        _sizeLabel.Visibility = Visibility.Visible;
        Canvas.SetLeft(_sizeLabel, r.X);
        Canvas.SetTop(_sizeLabel, r.Bottom + 36 > _root.ActualHeight ? r.Y - 34 : r.Bottom + 6);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_root);
        if (_mode == OverlayMode.Color)
        {
            var (x, y) = ToScreenPixel(p);
            _session.Complete(new OverlayResult(_capture, new Int32Rect(x, y, 1, 1), x, y, Keyboard.Modifiers));
            return;
        }

        if (_dragStart is not { } start) return;
        ReleaseMouseCapture();
        _dragStart = null;

        var r = new Rect(start, p);
        var (x1, y1) = ToScreenPixel(r.TopLeft);
        var (x2, y2) = ToScreenPixel(r.BottomRight);
        if (x2 - x1 < 4 || y2 - y1 < 4)
        {
            _selection.Visibility = Visibility.Collapsed;
            _sizeLabel.Visibility = Visibility.Collapsed;
            UpdateDim();
            return;
        }
        _session.Complete(new OverlayResult(_capture, new Int32Rect(x1, y1, x2 - x1, y2 - y1), x1, y1, Keyboard.Modifiers));
    }

    // ------------------------------------------------------------------ dibujo

    private void UpdateDim(Rect? hole = null)
    {
        if (_mode != OverlayMode.Text) return;
        var full = new RectangleGeometry(new Rect(0, 0, _root.ActualWidth, _root.ActualHeight));
        _dim.Data = hole is { } h
            ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(h))
            : full;
    }

    private void UpdateLens(Point p)
    {
        var (x, y) = ToScreenPixel(p);
        var half = _zoomPixels / 2;
        _lens.Source = _capture.Crop(new Int32Rect(x - half, y - half, _zoomPixels, _zoomPixels));

        var cell = LensSize / _zoomPixels;
        var marker = ((Grid)_lensBorder.Child).Children.OfType<Rectangle>().First();
        marker.Width = marker.Height = cell;

        var (r, g, b) = _capture.PixelAt(x, y);
        _swatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        SetPillText(_colorLabel, $"#{r:X2}{g:X2}{b:X2}   rgb({r}, {g}, {b})");

        var lx = p.X + 22;
        var ly = p.Y + 22;
        if (lx + LensSize + 8 > _root.ActualWidth) lx = p.X - LensSize - 22;
        if (ly + LensSize + 44 > _root.ActualHeight) ly = p.Y - LensSize - 60;
        Canvas.SetLeft(_lensBorder, lx);
        Canvas.SetTop(_lensBorder, ly);
        Canvas.SetLeft(_colorLabel, lx);
        Canvas.SetTop(_colorLabel, ly + LensSize + 8);
    }
}
