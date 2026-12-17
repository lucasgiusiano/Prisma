using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;
using Prisma.Core.Colors;

namespace Prisma.App.UI.Pages;

public partial class ColorPickerPage : UserControl
{
    private static AppServices S => App.Services;

    private sealed record FormatRow(string Name, string Value);

    public ColorPickerPage()
    {
        InitializeComponent();
        DataContext = S.Settings.App.ColorPicker;
        FormatCombo.ItemsSource = ColorFormats.All.Select(f => f.Name).ToList();
        HistoryList.ItemsSource = S.ColorPicker.History;
        Loaded += (_, _) => { S.ColorPicker.ColorPicked += OnPicked; UpdateEmpty(); if (S.ColorPicker.History.FirstOrDefault() is { } h) ShowDetail(h); };
        Unloaded += (_, _) => S.ColorPicker.ColorPicked -= OnPicked;
    }

    private void OnPicked(Rgb c, string text, bool? copied) { UpdateEmpty(); ShowDetail(c.Hex); }

    private void UpdateEmpty() =>
        EmptyText.Visibility = S.ColorPicker.History.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void ShowDetail(string hex)
    {
        if (!Rgb.TryParseHex(hex, out var c)) return;
        DetailPanel.Visibility = Visibility.Visible;
        DetailSwatch.Background = HexToBrushConverter.FromRgb(c);
        FormatList.ItemsSource = ColorFormats.All.Select(f => new FormatRow(f.Name, f.Format(c))).ToList();
    }

    private void Pick_Click(object sender, RoutedEventArgs e) => _ = S.ColorPicker.PickAsync();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        S.ColorPicker.ClearHistory();
        DetailPanel.Visibility = Visibility.Collapsed;
        UpdateEmpty();
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is string hex) ShowDetail(hex);
    }

    private void CopyFormat_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is FormatRow row)
        {
            if (!Tools.ClipboardHelper.SetText(row.Value))
            {
                S.Osd.ShowMessage("\uE7BA", Tools.ClipboardHelper.FailedMessage);
                return;
            }
            S.Osd.ShowMessage("", L.F("{0} copiado", row.Value));
        }
    }
}
