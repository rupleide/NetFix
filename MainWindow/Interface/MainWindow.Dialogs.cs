using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public enum DialogTone
{
    Normal,
    Success,
    Warning,
    Error
}

public partial class MainWindow
{
    private Border? _activeDialogOverlay;

    private static Color DialogToneColor(DialogTone tone) => tone switch
    {
        DialogTone.Warning => NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08),
        DialogTone.Error => NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44),
        DialogTone.Success => NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E),
        _ => NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA)
    };

    private static Color ModalShade() => NetFix.Services.ThemeService.IsLight
        ? NetFix.Services.ThemeService.Scrim(0xB8)
        : Color.FromArgb(0xB8, 0x0A, 0x0A, 0x0A);

    private void CloseActiveDialog()
    {
        if (_activeDialogOverlay is null) return;
        var overlay = _activeDialogOverlay;
        _activeDialogOverlay = null;
        RemoveLayerAnimated(MainGrid, overlay);
    }

    private void ShowDialogCard(
        string title,
        string message,
        string iconKey,
        DialogTone tone,
        string primaryText,
        Action? onPrimary,
        string? secondaryText = "Отмена",
        Action? onSecondary = null,
        UIElement? extra = null,
        string? linkText = null,
        Action? onLink = null,
        Action? onDismiss = null,
        Func<bool>? canClose = null,
        UIElement? wideContent = null,
        double width = 420)
    {
        CloseActiveDialog();
        var accent = DialogToneColor(tone);

        var iconHost = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x1F, accent.R, accent.G, accent.B)),
            VerticalAlignment = VerticalAlignment.Top,
            Child = CreateComponentIcon(iconKey, 20, accent)
        };
        if (iconHost.Child is FrameworkElement iconElement)
        {
            iconElement.HorizontalAlignment = HorizontalAlignment.Center;
            iconElement.VerticalAlignment = VerticalAlignment.Center;
        }

        var heading = FaqText(title, 16, primary: true);
        heading.FontWeight = FontWeights.SemiBold;
        heading.TextWrapping = TextWrapping.Wrap;
        var body = FaqText(message, 13, primary: false, top: 6);
        body.TextWrapping = TextWrapping.Wrap;

        var textColumn = new StackPanel { Children = { heading, body } };
        if (extra is not null)
        {
            if (extra is FrameworkElement extraElement) extraElement.Margin = new Thickness(0, 12, 0, 0);
            textColumn.Children.Add(extra);
        }

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        iconHost.Margin = new Thickness(0, 0, 14, 0);
        Grid.SetColumn(textColumn, 1);
        header.Children.Add(iconHost);
        header.Children.Add(textColumn);

        bool answered = false;
        void Answer(Action? action)
        {
            if (answered) return;
            answered = true;
            CloseActiveDialog();
            try
            {
                action?.Invoke();
            }
            catch (Exception ex)
            {
                AppendLog($"Действие не выполнено: {ex.Message}", "error");
                ShowNotification("Ошибка", ex.Message, isError: true);
            }
        }

        var primary = new Button
        {
            Style = (Style)FindResource("PillButton"),
            Content = new TextBlock { Text = primaryText },
            MinWidth = 112,
            Margin = new Thickness(0, 0, 8, 0)
        };
        primary.Click += (_, _) =>
        {
            if (canClose is not null && !canClose()) return;
            Answer(onPrimary);
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
            Children = { primary }
        };
        Button? secondary = null;
        if (secondaryText is not null)
        {
            secondary = new Button
            {
                Style = (Style)FindResource("OutlinePillButton"),
                Content = new TextBlock { Text = secondaryText }
            };
            secondary.Click += (_, _) => Answer(onSecondary);
            buttons.Children.Add(secondary);
        }

        var content = new StackPanel { Children = { header } };
        if (wideContent is not null)
        {
            if (wideContent is FrameworkElement wideElement) wideElement.Margin = new Thickness(0, 16, 0, 0);
            content.Children.Add(wideContent);
        }
        content.Children.Add(buttons);
        if (linkText is not null)
        {
            var link = new Button
            {
                Style = (Style)FindResource("TextLinkButton"),
                Content = linkText,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            link.Click += (_, _) => Answer(onLink);
            content.Children.Add(link);
        }

        var card = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1E, 0x1E, 0x1E)),
            BorderBrush = (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(24, 20, 24, 20),
            Width = width,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = content
        };
        AddCardGlow(card, DialogGlow(tone));
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;

        var overlay = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Scrim(0x99)),
            Child = card,
            Focusable = true
        };
        overlay.MouseLeftButtonDown += (_, _) => Answer(onDismiss ?? onSecondary);
        overlay.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Answer(onDismiss ?? onSecondary);
        };
        Panel.SetZIndex(overlay, 110);
        Grid.SetRowSpan(overlay, 10);
        Grid.SetColumnSpan(overlay, 10);
        _activeDialogOverlay = overlay;
        MainGrid.Children.Add(overlay);

        PlayEnterAnimation(card, 8, 0.2);
        (tone == DialogTone.Error && secondary is not null ? secondary : primary).Focus();
    }

    private Border CreateDialogSwitch(string text, bool isChecked, out System.Windows.Controls.CheckBox toggle)
    {
        var label = FaqText(text, 13, primary: true);
        label.TextWrapping = TextWrapping.Wrap;
        toggle = new System.Windows.Controls.CheckBox
        {
            Style = (Style)FindResource("SettingsSwitchRow"),
            Content = label,
            IsChecked = isChecked,
            Margin = new Thickness(-10, -7, -10, -7)
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(toggle, true);
        return new Border { Child = toggle };
    }

    private static UIElement CreateDialogNote(string text, Color accent)
    {
        var note = new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(accent)
        };
        return new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 8),
            Background = new SolidColorBrush(Color.FromArgb(0x14, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            Child = note
        };
    }

    private Border CreateDialogField(string label, string hint, bool mono, out TextBox box)
    {
        var textBox = new TextBox
        {
            Style = (Style)FindResource("NfTextBox"),
            FontFamily = (FontFamily)FindResource(mono ? "FontMono" : "FontText")
        };

        var caption = FaqText(label, 12, primary: true);
        caption.FontWeight = FontWeights.SemiBold;
        if (hint.Length > 0)
        {
            caption = new TextBlock();
            caption.Inlines.Add(new System.Windows.Documents.Run(label) { FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("BrushTextPrimary") });
            caption.Inlines.Add(new System.Windows.Documents.Run("  " + hint) { Foreground = (Brush)FindResource("BrushTextSecondary") });
            caption.FontSize = 12;
        }
        caption.Margin = new Thickness(0, 0, 0, 6);

        var host = new Border { Child = new StackPanel { Children = { caption, textBox } }, Margin = new Thickness(0, 0, 0, 10) };
        box = textBox;
        return host;
    }
}
