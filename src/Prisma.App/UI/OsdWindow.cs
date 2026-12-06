using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Prisma.App.Interop;

namespace Prisma.App.UI;

/// <summary>Píldora flotante no-activable (brillo por atajo, "color copiado", "texto copiado").</summary>
public sealed class OsdWindow : Window
{
    private readonly TextBlock _icon;
    private readonly TextBlock _text;
    private readonly Border _swatch;
    private readonly ProgressBar _bar;
    private readonly TextBlock _value;
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(1.6) };

    public OsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        IsHitTestVisible = false;

        _icon = new TextBlock { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        _swatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 10, 0), BorderBrush = (Brush)FindResource("StrokeStrong"), BorderThickness = new Thickness(1) };
        _text = new TextBlock { Foreground = Brushes.White, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis };
        _bar = new ProgressBar { Width = 150, Height = 4, Minimum = 0, Maximum = 100, Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("Accent"), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(0) };
        _value = new TextBlock { Foreground = (Brush)FindResource("TextSecondary"), FontSize = 13, Width = 28, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

        Content = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(18, 12, 18, 12),
            CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x20, 0x20, 0x23)),
            BorderBrush = (Brush)FindResource("StrokeStrong"),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.45 },
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, _swatch, _text, _bar, _value } },
        };

        _hide.Tick += (_, _) => { _hide.Stop(); FadeOut(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = Native.GetExStyle(hwnd) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)ex);
        };
    }

    public void ShowMessage(string icon, string text, Brush? swatch = null)
    {
        _icon.Text = icon;
        _text.Text = text;
        _swatch.Visibility = swatch is null ? Visibility.Collapsed : Visibility.Visible;
        _swatch.Background = swatch;
        _icon.Visibility = swatch is null ? Visibility.Visible : Visibility.Collapsed;
        _bar.Visibility = _value.Visibility = Visibility.Collapsed;
        Pop();
    }

    public void ShowLevel(string icon, string label, int value)
    {
        _icon.Text = icon;
        _icon.Visibility = Visibility.Visible;
        _swatch.Visibility = Visibility.Collapsed;
        _text.Text = label;
        _bar.Value = value;
        _value.Text = value.ToString();
        _bar.Visibility = _value.Visibility = Visibility.Visible;
        Pop();
    }

    private void Pop()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        UpdateLayout();

        // Centrado abajo del área de trabajo del monitor donde está el mouse.
        Native.GetCursorPos(out var pt);
        var work = Native.GetMonitorInfo(Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST)).rcWork;
        var hwnd = new WindowInteropHelper(this).Handle;
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var w = (int)(ActualWidth * scale);
        var h = (int)(ActualHeight * scale);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, work.Left + (work.Width - w) / 2, work.Bottom - h - (int)(48 * scale), 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        _hide.Stop();
        _hide.Start();
    }

    private void FadeOut()
    {
        var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        anim.Completed += (_, _) => { if (!_hide.IsEnabled) Hide(); };
        BeginAnimation(OpacityProperty, anim);
    }
}
