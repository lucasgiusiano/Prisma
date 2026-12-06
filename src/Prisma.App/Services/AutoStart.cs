using Microsoft.Win32;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Services;

internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Prisma";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(Name, $"\"{Environment.ProcessPath}\" --tray");
            else if (key.GetValue(Name) is not null)
                key.DeleteValue(Name);
        }
        catch (Exception ex) { Log.Error("AutoStart", ex); }
    }
}
