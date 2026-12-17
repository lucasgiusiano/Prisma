using System.Windows;
using System.Windows.Controls;
using Prisma.Core.Taskbar;

namespace Prisma.App.UI.Pages;

public partial class AppearanceEditor : UserControl
{
    public AppearanceEditor(TaskbarAppearance appearance)
    {
        InitializeComponent();
        DataContext = appearance;
        EnabledRow.Visibility = appearance is OptionalTaskbarAppearance ? Visibility.Visible : Visibility.Collapsed;
        UpdateBlurRow();

        if (appearance is WindowStateAppearance w)
        {
            var count = w.Rules.ProcessName.Count + w.Rules.WindowClass.Count + w.Rules.WindowTitle.Count;
            RulesText.Visibility = Visibility.Visible;
            RulesText.Text = count == 0
                ? L.T("Sin reglas por aplicación. Se agregan en taskbar.json (rules → process_name / window_class / window_title), igual que en TranslucentTB.")
                : L.F("{0} regla(s) por aplicación definidas en taskbar.json.", count);
        }
    }

    private void OnAccentChanged(object sender, SelectionChangedEventArgs e) => UpdateBlurRow();

    // El radio solo lo usa el desenfoque (acrílico tiene el radio fijo de Windows).
    // Se mira el ComboBox (no el modelo) porque SelectionChanged puede llegar antes que el binding.
    private void UpdateBlurRow()
    {
        if (BlurRow is null || AccentBox is null) return; // durante InitializeComponent
        BlurRow.Visibility = AccentBox.SelectedValue is AccentType.Blur ? Visibility.Visible : Visibility.Collapsed;
    }
}
