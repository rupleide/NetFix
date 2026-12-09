using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public partial class MainWindow
{
    private void RefreshBackupList()
    {
        BackupListContainer.Children.Clear();
        var entries = BackupService.List();
        if (entries.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(14, 18, 14, 18), HorizontalAlignment = HorizontalAlignment.Center };
            var icon = CreateComponentIcon("LucideHistory", 22, ComponentNeutral);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 0, 8);
            empty.Children.Add(icon);
            var title = ComponentText("Резервных копий пока нет", 14, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary"));
            title.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(title);
            var hint = ComponentText("Создайте копию перед обновлением", 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 3, 0, 0);
            empty.Children.Add(hint);
            BackupListContainer.Children.Add(empty);
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            if (i > 0)
                BackupListContainer.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(10, 0, 10, 0) });
            BackupListContainer.Children.Add(CreateBackupRow(entries[i]));
        }
    }

    private Button CreateBackupRow(BackupEntry entry)
    {
        var m = entry.Manifest;
        var (kind, accent) = m.IsBaseline ? ("Исходная", BackupAccentGreen)
            : m.IsAuto ? ("Авто", ComponentOrange)
            : ("Вручную", NetFix.Services.ThemeService.Rgb(0x3b, 0x82, 0xf6));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { Margin = new Thickness(0, 9, 8, 9) };
        var reason = ComponentText(string.IsNullOrWhiteSpace(m.Reason) ? "Без названия" : m.Reason, 14, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary"));
        reason.TextWrapping = TextWrapping.Wrap;
        reason.ToolTip = m.Reason;
        info.Children.Add(reason);

        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        meta.Children.Add(ComponentText(FormatBackupDate(m.CreatedAt), 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary")));
        meta.Children.Add(ComponentText($"  ·  {FormatBackupSize(m.SizeBytes)}  ·  ", 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary")));
        meta.Children.Add(ComponentText(kind, 12.5, FontWeights.SemiBold, new SolidColorBrush(accent)));
        info.Children.Add(meta);

        var contents = string.Join("  ·  ", DescribeBackupContents(m));
        if (contents.Length > 0)
        {
            var line = ComponentText(contents, 12, FontWeights.Normal, ThemeBrush("BrushTextMuted"));
            line.TextWrapping = TextWrapping.Wrap;
            line.Margin = new Thickness(0, 3, 0, 0);
            info.Children.Add(line);
        }
        grid.Children.Add(info);

        var delete = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 30,
            Height = 30,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Удалить копию",
            Content = CreateComponentIcon("LucideTrash", 18, ComponentNeutral)
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(delete, true);
        delete.Click += (_, args) =>
        {
            args.Handled = true;
            ConfirmDelete(entry);
        };
        Grid.SetColumn(delete, 1);
        grid.Children.Add(delete);

        var row = new Button
        {
            Style = (Style)FindResource("ServiceRowButton"),
            Height = double.NaN,
            MinHeight = 56,
            Content = grid,
            ToolTip = "Нажмите, чтобы восстановить"
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.Click += (_, _) => _ = ConfirmRestoreAsync(entry);
        return row;
    }
}
