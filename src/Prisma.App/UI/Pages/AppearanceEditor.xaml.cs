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
        if (appearance is RuleSet)
        {
            EnabledRow.Title = L.T("Usar esta regla");
            EnabledRow.Description = L.T("Si está apagada, se usa la apariencia del estado.");
        }
        UpdateBlurRow();

        if (appearance is WindowStateAppearance w)
        {
            _rules = w.Rules;
            RulesSection.Visibility = Visibility.Visible;
            BuildRules();
        }
    }

    private readonly RuleCollection? _rules;

    private void BuildRules()
    {
        if (_rules is null) return;
        RulesPanel.Children.Clear();
        foreach (var (kind, key, rule) in RuleEditorWindow.All(_rules).ToList())
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var effect = rule.Enabled ? Labels.Accents.First(a => a.Value == rule.Accent).Label : L.T("Desactivada");
            row.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = key, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = $"{RuleEditorWindow.KindLabel(kind)} · {effect}", Style = (Style)FindResource("Caption") },
                },
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(IconButton("\uE70F", L.T("Editar"), () =>
            {
                if (DialogChrome.ShowFor(new RuleEditorWindow(_rules, kind, key), this)) BuildRules();
            }));
            buttons.Children.Add(IconButton("\uE74D", L.T("Borrar"), () =>
            {
                RuleEditorWindow.Dictionary(_rules, kind).Remove(key);
                App.Services.Settings.Flush();
                BuildRules();
            }));
            Grid.SetColumn(buttons, 1);
            row.Children.Add(buttons);
            RulesPanel.Children.Add(new Border { Style = (Style)FindResource("CardBorder"), Padding = new Thickness(14, 8, 8, 8), Child = row });
        }
    }

    private Button IconButton(string glyph, string tip, Action onClick)
    {
        var b = new Button
        {
            Style = (Style)FindResource("SubtleButton"),
            ToolTip = tip,
            Content = new TextBlock { Style = (Style)FindResource("Icon"), Text = glyph, FontSize = 14 },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        if (_rules is not null && DialogChrome.ShowFor(new RuleEditorWindow(_rules), this)) BuildRules();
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
