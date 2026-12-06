using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Prisma.Core.Colors;
using Prisma.Core.Taskbar;

namespace Prisma.App.UI;

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = value as string;
        if (HexColor.TryParse(s, out var c))
        {
            var b = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }
        return Brushes.Transparent;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;

    public static Brush FromRgb(Rgb c)
    {
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is Visibility.Visible) ^ Invert;
}

public sealed record AccentOption(AccentType Value, string Label);

public static class Labels
{
    public static readonly AccentOption[] Accents =
    [
        new(AccentType.Normal, "Normal (Windows)"),
        new(AccentType.Opaque, "Opaco"),
        new(AccentType.Clear, "Transparente"),
        new(AccentType.Blur, "Desenfoque"),
        new(AccentType.Acrylic, "Acrílico"),
    ];

    public static string State(TaskbarState s) => s switch
    {
        TaskbarState.Desktop => "Escritorio",
        TaskbarState.VisibleWindow => "Ventana visible",
        TaskbarState.MaximizedWindow => "Ventana maximizada",
        TaskbarState.StartOpened => "Inicio abierto",
        TaskbarState.SearchOpened => "Búsqueda abierta",
        TaskbarState.TaskViewOpened => "Vista de tareas",
        TaskbarState.BatterySaver => "Ahorro de batería",
        _ => s.ToString(),
    };
}
