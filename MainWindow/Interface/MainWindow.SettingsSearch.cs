using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Border = System.Windows.Controls.Border;
using Panel = System.Windows.Controls.Panel;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Brush = System.Windows.Media.Brush;
using TextBox = System.Windows.Controls.TextBox;

namespace NetFix;

public partial class MainWindow
{
    private const double SettingsSectionHeaderFontSize = 11.5;

    private readonly Dictionary<UIElement, Visibility> _settingsSearchOriginalVisibility = [];

    private TextBox? _settingsSearchBox;

    private void BuildSettingsSearch()
    {
        if (_settingsSearchBox is not null) return;
        var shell = CreateSearchBox("Поиск по настройкам", compact: false, ApplySettingsSearchAndScroll);
        _settingsSearchBox = (TextBox)shell.Tag;
        _settingsSearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _settingsSearchBox.Text.Length == 0) return;
            _settingsSearchBox.Clear();
            e.Handled = true;
        };
        SettingsSearchSlot.Content = shell;
    }

    private void ApplySettingsSearchAndScroll(string query)
    {
        ApplySettingsSearch(query);
        SettingsScroll.ScrollToTop();
    }

    private void ApplySettingsSearch(string query)
    {
        if (SettingsSearchSlot.Parent is not StackPanel root) return;

        if (query.Length == 0)
        {
            foreach (var (element, visibility) in _settingsSearchOriginalVisibility)
                element.Visibility = visibility;
            _settingsSearchOriginalVisibility.Clear();
            SettingsSearchEmpty.Visibility = Visibility.Collapsed;
            return;
        }

        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool anyMatch = false;
        TextBlock? header = null;
        bool headerHasMatch = false;
        bool previousMatched = false;

        void CloseSection()
        {
            if (header is null) return;
            header.Visibility = headerHasMatch ? RememberedVisibility(header) : Visibility.Collapsed;
        }

        foreach (UIElement child in root.Children)
        {
            if (child == SettingsSearchSlot || child == SettingsSearchEmpty) continue;

            if (child is TextBlock { FontSize: SettingsSectionHeaderFontSize } title)
            {
                CloseSection();
                Remember(title);
                header = title;
                headerHasMatch = false;
                continue;
            }

            bool matched = child switch
            {
                Border { Child: StackPanel rows } => FilterRows(rows, words),
                Border { Child: Grid grid } when grid == ThemeChoicePanel => previousMatched,
                _ => MatchesUnit(child, words)
            };
            previousMatched = matched;

            Remember(child);
            child.Visibility = matched ? RememberedVisibility(child) : Visibility.Collapsed;
            if (matched && RememberedVisibility(child) == Visibility.Visible)
            {
                headerHasMatch = true;
                anyMatch = true;
            }
        }
        CloseSection();

        SettingsSearchEmpty.Visibility = anyMatch ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool FilterRows(StackPanel rows, string[] words)
    {
        bool any = false;
        foreach (UIElement row in rows.Children)
        {
            Remember(row);
            if (row is Border { Child: null, Height: 1 })
            {
                row.Visibility = Visibility.Collapsed;
                continue;
            }

            bool matched = MatchesUnit(row, words);
            row.Visibility = matched ? RememberedVisibility(row) : Visibility.Collapsed;
            any |= matched && RememberedVisibility(row) == Visibility.Visible;
        }
        return any;
    }

    private void Remember(UIElement element) => _settingsSearchOriginalVisibility.TryAdd(element, element.Visibility);

    private Visibility RememberedVisibility(UIElement element) =>
        _settingsSearchOriginalVisibility.TryGetValue(element, out var visibility) ? visibility : element.Visibility;

    private static bool MatchesUnit(DependencyObject element, string[] words)
    {
        var text = new System.Text.StringBuilder();
        CollectText(element, text);
        string haystack = text.ToString();
        foreach (var word in words)
            if (!haystack.Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static void CollectText(DependencyObject element, System.Text.StringBuilder text)
    {
        switch (element)
        {
            case TextBlock block:
                text.Append(block.Text).Append(' ');
                break;
            case ContentControl { Content: string content }:
                text.Append(content).Append(' ');
                break;
        }
        foreach (var child in LogicalTreeHelper.GetChildren(element))
            if (child is DependencyObject nested) CollectText(nested, text);
    }
}
