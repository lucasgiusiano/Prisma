using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Prisma.Core.Taskbar;

namespace Prisma.App.UI.Controls;

/// <summary>Editor de color #RRGGBBAA: muestra, hex, opacidad y "tomar de la pantalla".</summary>
public sealed class ColorField : StackPanel
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(ColorField),
        new FrameworkPropertyMetadata("#00000000", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorField)d).Sync()));

    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private readonly Border _swatch;
    private readonly TextBox _hex;
    private readonly Slider _alpha;
    private readonly TextBlock _alphaLabel;
    private bool _syncing;

    public ColorField()
    {
        Orientation = Orientation.Horizontal;

        // Damero detrás de la muestra para que se note la transparencia.
        var checker = new DrawingBrush
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute,
            Drawing = new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x5A)), null,
                new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 4, 4)), new RectangleGeometry(new Rect(4, 4, 4, 4)) } }),
        };
        _swatch = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.FindResource("StrokeStrong") };
        Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Background = checker, Child = _swatch,
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });

        _hex = new TextBox { Width = 96, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        _hex.LostFocus += (_, _) => CommitHex();
        _hex.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CommitHex(); };
        Children.Add(_hex);

        _alpha = new Slider { Width = 110, Minimum = 0, Maximum = 255, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = true, TickFrequency = 1, ToolTip = L.T("Opacidad del tinte") };
        _alpha.ValueChanged += (_, _) => CommitAlpha();
        Children.Add(_alpha);

        _alphaLabel = new TextBlock { Width = 36, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.FindResource("TextSecondary") };
        Children.Add(_alphaLabel);

        var pick = new Button { Content = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.FindResource("IconFont") },
            Style = (Style)Application.Current.FindResource("SubtleButton"), ToolTip = L.T("Tomar color de la pantalla"), Margin = new Thickness(4, 0, 0, 0) };
        pick.Click += async (_, _) =>
        {
            var rgb = await App.Services.ColorPicker.PickAsync(copy: false);
            if (rgb is { } c)
            {
                var cur = HexColor.Parse(Value);
                Value = new HexColor(c.R, c.G, c.B, cur.A == 0 ? (byte)0x80 : cur.A).ToString();
            }
        };
        Children.Add(pick);

        Sync();
    }

    private void Sync()
    {
        _syncing = true;
        var c = HexColor.Parse(Value);
        _swatch.Background = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
        _hex.Text = c.ToString();
        _alpha.Value = c.A;
        _alphaLabel.Text = $"{Math.Round(c.A / 2.55)}%";
        _syncing = false;
    }

    private void CommitHex()
    {
        if (_syncing) return;
        if (HexColor.TryParse(_hex.Text, out var c)) Value = c.ToString();
        else Sync();
    }

    private void CommitAlpha()
    {
        if (_syncing) return;
        var c = HexColor.Parse(Value);
        Value = (c with { A = (byte)_alpha.Value }).ToString();
    }
}
