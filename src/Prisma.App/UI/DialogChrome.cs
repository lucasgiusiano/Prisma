using System.Windows;
using System.Windows.Interop;
using Prisma.App.Interop;

namespace Prisma.App.UI;

/// <summary>Barra de título oscura (igual que la ventana de configuración) para los diálogos.</summary>
public static class DialogChrome
{
    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            Native.SetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            Native.SetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR */, 0x001B1919);
        };
    }

    /// <summary>Muestra el diálogo sobre la ventana dueña del elemento y devuelve si se guardó.</summary>
    public static bool ShowFor(Window dialog, DependencyObject owner)
    {
        dialog.Owner = Window.GetWindow(owner);
        return dialog.ShowDialog() == true;
    }
}
