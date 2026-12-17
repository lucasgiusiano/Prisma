using System.Windows;
using Prisma.App.Services;
using Prisma.Core.Settings;

namespace Prisma.App.UI;

/// <summary>Crear o editar un nivel de brillo guardado.</summary>
public partial class PresetEditorWindow : Window
{
    private static AppServices S => App.Services;
    private static BrightnessSettings B => S.Settings.App.Brightness;
    private readonly BrightnessPreset? _original;

    /// <param name="preset">Null para crear uno nuevo.</param>
    public PresetEditorWindow(BrightnessPreset? preset)
    {
        InitializeComponent();
        DialogChrome.Apply(this);
        _original = preset;
        Heading.Text = preset is null ? L.T("Nuevo nivel") : L.T("Editar nivel");
        NameBox.Text = preset?.Name ?? NextName();
        HotkeyInput.Hotkey = preset?.Hotkey;
        Editor.Load(preset);
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private static string NextName()
    {
        for (var i = B.Presets.Count + 1; ; i++)
            if (S.Brightness.FindPreset(L.F("Nivel {0}", i)) is null) return L.F("Nivel {0}", i);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0) { Error(L.T("Ponele un nombre.")); return; }
        if (B.Presets.Any(p => p != _original && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            Error(L.F("Ya hay un nivel que se llama «{0}».", name));
            return;
        }

        var target = _original ?? new BrightnessPreset();
        var draft = new BrightnessPreset();
        if (!Editor.TrySave(draft)) { Error(L.T("Marcá al menos un monitor.")); return; }

        var oldName = target.Name;
        target.Name = name;
        target.Hotkey = HotkeyInput.Hotkey;
        target.CopyValuesFrom(draft);

        if (_original is null) B.Presets.Add(target);
        else if (!oldName.Equals(name, StringComparison.Ordinal))
        {
            // Los horarios apuntan al nivel por nombre: seguirlo en el renombre.
            foreach (var entry in B.Schedule.Where(x => x.Preset.Equals(oldName, StringComparison.OrdinalIgnoreCase)))
                entry.Preset = name;
        }

        S.Settings.Flush();
        DialogResult = true;
    }

    private void Error(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
