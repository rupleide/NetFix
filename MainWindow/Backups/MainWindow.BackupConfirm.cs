using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetFix.Models;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public partial class MainWindow
{
    private bool IsBackupViewVisible() => HeaderBackupView.IsVisible;

    private void CloseInlineBackupConfirm()
    {
        SmoothClear(BackupConfirmHost);
        _isDialogOpen = false;
    }

    private void ShowInlineBackupConfirm(string title, string message, string confirmText, Action onConfirm,
        bool showCancel = true, IReadOnlyList<BackupChange>? changes = null, string? warning = null)
    {
        if (_isDialogOpen) return;
        _isDialogOpen = true;

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = (FontFamily)FindResource("FontAccent"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("BrushTextPrimary"),
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(message))
        {
            var text = ComponentText(message, 12, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(text);
        }

        if (changes is not null)
            AddChangePreview(body, changes);

        if (warning is not null)
        {
            var plate = CreateVersionWarning(warning);
            plate.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(plate);
        }

        var confirm = CreateComponentButton(confirmText, filled: true);
        confirm.MinWidth = 112;
        confirm.Click += (_, _) =>
        {
            CloseInlineBackupConfirm();
            onConfirm();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(confirm);
        if (showCancel)
        {
            var cancel = CreateComponentButton("Отмена", filled: false);
            cancel.Margin = new Thickness(8, 0, 0, 0);
            cancel.Click += (_, _) => CloseInlineBackupConfirm();
            buttons.Children.Add(cancel);
        }
        body.Children.Add(buttons);

        var confirmCard = new Border
        {
            Background = ThemeBrush("BrushSurface"),
            BorderBrush = ThemeBrush("BrushBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 12, 0, 0),
            Child = body
        };
        AddCardGlow(confirmCard, GrayTileGlow());
        SmoothShow(BackupConfirmHost, confirmCard);
        PlayEnterAnimation(BackupConfirmHost, 8, 0.2);
        BackupConfirmHost.BringIntoView();
    }

    private void AddChangePreview(StackPanel body, IReadOnlyList<BackupChange> changes)
    {
        var changed = changes.Where(c => c.Changed).ToList();
        var unchanged = changes.Where(c => !c.Changed).Select(c => c.Name).ToList();

        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var header = ComponentText("Сейчас → Из копии", 11.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
        header.HorizontalAlignment = HorizontalAlignment.Right;
        header.Margin = new Thickness(0, 0, 0, 2);
        list.Children.Add(header);

        for (int i = 0; i < changed.Count; i++)
        {
            if (i > 0)
                list.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)) });

            var row = new Grid { MinHeight = 42, Margin = new Thickness(0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = ComponentText(changed[i].Name, 13, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary"));
            row.Children.Add(name);
            var value = CreateChangeValue(changed[i]);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            list.Children.Add(row);
        }
        body.Children.Add(list);

        if (unchanged.Count > 0)
            body.Children.Add(CreateUnchangedToggle(unchanged));
    }

    private TextBlock CreateChangeValue(BackupChange change)
    {
        var value = ComponentText("", 12, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        value.TextAlignment = TextAlignment.Right;
        value.TextWrapping = TextWrapping.Wrap;
        value.MaxWidth = 200;
        value.Margin = new Thickness(12, 0, 0, 0);

        if (change.Saved == "из копии")
        {
            value.Inlines.Add(new System.Windows.Documents.Run("будет заменён") { Foreground = ThemeBrush("BrushTextPrimary") });
        }
        else if (change.Saved == change.Current)
        {
            value.Inlines.Add(new System.Windows.Documents.Run("файлы вернутся из копии") { Foreground = ThemeBrush("BrushTextPrimary") });
        }
        else
        {
            value.Inlines.Add(new System.Windows.Documents.Run(change.Current));
            value.Inlines.Add(new System.Windows.Documents.Run(" → "));
            value.Inlines.Add(new System.Windows.Documents.Run(change.Saved) { Foreground = ThemeBrush("BrushTextPrimary") });
        }
        return value;
    }

    private StackPanel CreateUnchangedToggle(IReadOnlyList<string> unchanged)
    {
        var host = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var details = ComponentText(string.Join(", ", unchanged), 12, FontWeights.Normal, ThemeBrush("BrushTextMuted"));
        details.TextWrapping = TextWrapping.Wrap;
        details.Margin = new Thickness(0, 0, 0, 4);
        details.Visibility = Visibility.Collapsed;

        var label = ComponentText($"Без изменений · {unchanged.Count}", 12, FontWeights.Normal, ThemeBrush("BrushTextMuted"));
        label.VerticalAlignment = VerticalAlignment.Center;
        var chevron = CreateComponentIcon("LucideChevronDown", 14, ((SolidColorBrush)ThemeBrush("BrushTextMuted")).Color);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        chevron.Margin = new Thickness(6, 0, 0, 0);
        chevron.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        chevron.RenderTransform = new RotateTransform(0);

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(label);
        content.Children.Add(chevron);
        var toggle = new Button
        {
            Content = content,
            Style = (Style)FindResource("TextLinkButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinHeight = 28
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(toggle, true);
        toggle.Click += (_, _) =>
        {
            bool open = details.Visibility != Visibility.Visible;
            details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            ((RotateTransform)chevron.RenderTransform).Angle = open ? 180 : 0;
            if (open) PlayEnterAnimation(details, 0, 0.14);
        };
        host.Children.Add(toggle);
        host.Children.Add(details);
        return host;
    }
}
