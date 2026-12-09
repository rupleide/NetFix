using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetFix.Models;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix.Views;

public partial class ImportModWindow : Window
{
    private readonly ModMeta _meta;

    public ImportModWindow(ModMeta meta)
    {
        _meta = meta;
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
        Controls.CardGlow.Attach(ModCard, this);
        Controls.CardGlow.Attach(ContentsCard, this);

        TypeIcon.Data = Icon(_meta.Type switch { "list" => "LucideList", "hosts" => "LucideGlobe", _ => "LucideLayers" });
        ModName.Text = _meta.Name;
        var version = _meta.Version.StartsWith('v') ? _meta.Version : "v" + _meta.Version;
        ModMetaText.Text = $"{version} · {_meta.Author}";
        ModDescription.Text = _meta.Description;
        ModDescription.Visibility = string.IsNullOrWhiteSpace(_meta.Description) ? Visibility.Collapsed : Visibility.Visible;

        AddContentRow(_meta.Type == "strategy", "Стратегия запуска (.bat)");
        AddContentRow(_meta.Type == "list", "Список доменов");
        AddContentRow(_meta.Type == "hosts", "Список hosts");
        AddContentRow(false, "Бинарные файлы");

        bool hasBat = _meta.Type == "strategy";
        var tint = hasBat ? NetFix.Services.ThemeService.Rgb(0xFB, 0x92, 0x3C) : NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);
        WarningCard.Background = new SolidColorBrush(Color.FromArgb(0x12, tint.R, tint.G, tint.B));
        WarningCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, tint.R, tint.G, tint.B));
        WarningIcon.Stroke = new SolidColorBrush(tint);
        WarningText.Text = hasBat
            ? "Внутри есть .bat-файл. Включайте мод, только если доверяете автору."
            : "Файл не из официального каталога. Проверьте, откуда он.";
    }

    private void AddContentRow(bool present, string label)
    {
        var brush = (System.Windows.Media.Brush)FindResource(present ? "BrushSuccess" : "BrushTextMuted");
        var icon = new System.Windows.Shapes.Path { Style = (Style)FindResource("NfIconPath"), Data = Icon(present ? "LucideCheck" : "LucideX"), Stroke = brush };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        row.Children.Add(new Viewbox { Width = 14, Height = 14, Margin = new Thickness(0, 0, 10, 0), Child = icon });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 13,
            Foreground = (System.Windows.Media.Brush)FindResource(present ? "BrushTextPrimary" : "BrushTextMuted")
        });
        ContentsList.Children.Add(row);
    }

    private Geometry Icon(string key) => (Geometry)FindResource(key);

    private void ImportBtn_Click(object sender, RoutedEventArgs e) { DialogResult = true; Close(); }
    private void CancelBtn_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => DragMove();
    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseBtn_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
}
