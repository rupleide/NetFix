using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using TextBox = System.Windows.Controls.TextBox;

namespace NetFix;

public partial class MainWindow
{
    private Border CreateSearchBox(string placeholderText, bool compact, Action<string> onChanged, Brush? background = null)
    {
        double fontSize = compact ? 13 : 14;
        var grid = new Grid { Margin = compact ? new Thickness(14, 0, 4, 0) : new Thickness(16, 0, 6, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(FaqIcon("LucideSearch", compact ? 16 : 18));

        var placeholder = FaqText(placeholderText, fontSize, primary: false);
        placeholder.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A));
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(compact ? 10 : 12, 0, 0, 0);
        placeholder.IsHitTestVisible = false;
        Grid.SetColumn(placeholder, 1);
        grid.Children.Add(placeholder);

        var box = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = (FontFamily)FindResource("FontText"),
            FontSize = fontSize,
            Foreground = (Brush)FindResource("BrushTextPrimary"),
            CaretBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5)),
            SelectionBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x52, 0x52, 0x5B)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(compact ? 8 : 9, 0, 0, 0),
            Padding = new Thickness(0)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(box, true);
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);

        var clear = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = compact ? 28 : 32,
            Height = compact ? 28 : 32,
            Visibility = Visibility.Collapsed,
            ToolTip = "Очистить",
            Content = FaqIcon("LucideX", compact ? 14 : 16)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(clear, true);
        clear.Click += (_, _) => { box.Text = ""; box.Focus(); };
        Grid.SetColumn(clear, 2);
        grid.Children.Add(clear);

        box.TextChanged += (_, _) =>
        {
            placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = box.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            onChanged(box.Text.Trim());
        };

        var shell = new Border
        {
            Height = compact ? 36 : 44,
            CornerRadius = new CornerRadius(compact ? 18 : 22),
            Background = background ?? (Brush)FindResource("BrushSurface"),
            BorderThickness = new Thickness(1),
            Tag = box,
            Child = grid
        };
        AttachSearchHighlight(shell, box);
        return shell;
    }

    private static void AttachSearchHighlight(Border shell, TextBox box)
    {
        var outline = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x1A, 0xFF, 0xFF, 0xFF));
        shell.BorderBrush = outline;
        void Update()
        {
            byte alpha = box.IsKeyboardFocused ? (byte)0x59 : shell.IsMouseOver ? (byte)0x33 : (byte)0x1A;
            var duration = TimeSpan.FromSeconds(alpha == 0x1A ? 0.1 : 0.075);
            outline.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(NetFix.Services.ThemeService.Argb(alpha, 0xFF, 0xFF, 0xFF), duration));
        }
        shell.MouseEnter += (_, _) => Update();
        shell.MouseLeave += (_, _) => Update();
        box.GotKeyboardFocus += (_, _) => Update();
        box.LostKeyboardFocus += (_, _) => Update();
    }

    private void InitSearchHighlights()
    {
        AttachSearchHighlight(FaqSearchBorder, FaqSearchBox);
        AttachSearchHighlight(DnsSearchBorder, DnsSearchBox);
        AttachSearchHighlight(ConnAppSearchBorder, ConnAppSearchBox);
    }
}
