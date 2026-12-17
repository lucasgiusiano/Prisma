using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;
using Prisma.App.Tools;

namespace Prisma.App.UI.Pages;

public partial class TextExtractorPage : UserControl
{
    private static AppServices S => App.Services;
    private sealed record LangItem(string Label, string? Tag);
    private bool _loading;

    public TextExtractorPage()
    {
        InitializeComponent();
        DataContext = S.Settings.App.TextExtractor;

        _loading = true;
        var items = new List<LangItem> { new(L.T("Automático"), null) };
        try
        {
            items.AddRange(TextExtractorService.AvailableLanguages.Select(l => new LangItem($"{l.DisplayName} ({l.LanguageTag})", l.LanguageTag)));
        }
        catch { /* sin WinRT OCR */ }
        NoLangCard.Visibility = items.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
        LanguageCombo.ItemsSource = items;
        LanguageCombo.SelectedItem = items.FirstOrDefault(i => i.Tag == S.Settings.App.TextExtractor.Language) ?? items[0];
        _loading = false;
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        S.Settings.App.TextExtractor.Language = (LanguageCombo.SelectedItem as LangItem)?.Tag;
    }

    private async void Try_Click(object sender, RoutedEventArgs e)
    {
        var text = await S.TextExtractor.ExtractAsync();
        if (text is null) return;
        LastText.Text = text;
        LastText.Visibility = Visibility.Visible;
    }
}
