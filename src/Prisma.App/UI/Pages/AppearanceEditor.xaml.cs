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

        if (appearance is WindowStateAppearance w)
        {
            var count = w.Rules.ProcessName.Count + w.Rules.WindowClass.Count + w.Rules.WindowTitle.Count;
            RulesText.Visibility = Visibility.Visible;
            RulesText.Text = count == 0
                ? "Sin reglas por aplicación. Se agregan en taskbar.json (rules → process_name / window_class / window_title), igual que en TranslucentTB."
                : $"{count} regla(s) por aplicación definidas en taskbar.json.";
        }
    }
}
