using System.Runtime.InteropServices;
using System.Windows;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Tools;

internal static class ClipboardHelper
{
    public static string FailedMessage => L.T("No se pudo copiar: otra app está usando el portapapeles");

    /// <summary>
    /// El portapapeles puede estar tomado por otra app un instante: reintentar.
    /// Devuelve false si no se pudo: hay que avisarlo (<see cref="FailedMessage"/>) en vez de decir «copiado».
    /// </summary>
    public static bool SetText(string text)
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(30);
            }
        }
        Log.Warn("No se pudo escribir en el portapapeles");
        return false;
    }
}
