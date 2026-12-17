using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Prisma.App.Audio;
using Prisma.App.Interop;
using Prisma.Core.Audio;
using Prisma.Core.Settings;

namespace Prisma.App.UI;

/// <summary>Notificación rápida al cambiar de dispositivo de audio: ícono + "Dispositivo de …" + nombre.</summary>
public sealed class DeviceToastWindow : Window
{
    private readonly TextBlock _glyph;
    private readonly Image _image;
    private readonly TextBlock _title;
    private readonly TextBlock _name;
    private readonly DispatcherTimer _hide = new();

    public DeviceToastWindow()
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

        _glyph = new TextBlock { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 26, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _image = new Image { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _title = new TextBlock { Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) };
        _name = new TextBlock { Foreground = (Brush)FindResource("TextPrimary"), FontSize = 13.5, MaxWidth = 440, TextTrimming = TextTrimming.CharacterEllipsis };

        var iconHost = new Grid { Width = 36, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _glyph, _image } };
        Content = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(18, 14, 24, 14),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x20, 0x20, 0x23)),
            BorderBrush = (Brush)FindResource("StrokeStrong"),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.45 },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { iconHost, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _name } } },
            },
        };

        _hide.Tick += (_, _) => { _hide.Stop(); FadeOut(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = Native.GetExStyle(hwnd) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)ex);
        };
    }

    /// <summary>Muestra el cambio. Si ya está visible, se actualiza en el lugar (no se apilan).</summary>
    public void Show(AudioSwitchInfo info, string name, AudioSettings settings)
    {
        _title.Text = info.Flow == AudioFlow.Playback ? L.T("Dispositivo de reproducción") : L.T("Dispositivo de grabación");
        _name.Text = info.IsMute ? (info.Flow == AudioFlow.Playback ? L.T("Silencio") : L.T("Micrófono silenciado")) : name;

        var system = settings.IconStyle == OsdIconStyle.System && !info.IsMute ? AudioIcons.SystemIcon(info.Device) : null;
        _image.Source = system;
        _image.Visibility = system is null ? Visibility.Collapsed : Visibility.Visible;
        _glyph.Visibility = system is null ? Visibility.Visible : Visibility.Collapsed;
        _glyph.Text = AudioIcons.Glyph(info.Device, info.Flow);

        _hide.Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.NotificationMs, 500, 10000));
        Pop(settings.NotificationPosition);
    }

    private void Pop(OsdPosition position)
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        UpdateLayout();

        // En el monitor donde está el mouse, dentro del área de trabajo.
        Native.GetCursorPos(out var pt);
        var work = Native.GetMonitorInfo(Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST)).rcWork;
        var hwnd = new WindowInteropHelper(this).Handle;
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var w = (int)(ActualWidth * scale);
        var h = (int)(ActualHeight * scale);
        var gap = (int)(24 * scale);

        var x = position switch
        {
            OsdPosition.TopLeft or OsdPosition.BottomLeft => work.Left + gap,
            OsdPosition.TopRight or OsdPosition.BottomRight => work.Right - w - gap,
            _ => work.Left + (work.Width - w) / 2,
        };
        var y = position is OsdPosition.TopCenter or OsdPosition.TopLeft or OsdPosition.TopRight
            ? work.Top + gap
            : work.Bottom - h - gap;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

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
