using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using NetFix.Models;
using NetFix.Services.Mods;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.IO.Path;
using TextBox = System.Windows.Controls.TextBox;

namespace NetFix;

public partial class MainWindow
{
    private static string ZapretRoot => NetFix.Services.ZapretPaths.ActiveRoot;
    private const double EditorBaseFontSize = 13;
    private static readonly Encoding EditorEncoding = new UTF8Encoding(false);

    private sealed record EditorFile(string Group, string Title, string? Subtitle, string Path, bool IsDomainList);

    private bool _fileEditorBuilt;
    private string? _fileEditorPath;
    private string _fileEditorOriginal = "";
    private bool _fileEditorLoading;
    private double _fileEditorFontSize = EditorBaseFontSize;
    private readonly StackPanel _fileEditorList = new();
    private readonly TextBox _fileEditorText = new();
    private readonly TextBlock _fileEditorGutter = new();
    private readonly TranslateTransform _fileEditorGutterShift = new();
    private readonly TextBlock _fileEditorName = new();
    private readonly Border _fileEditorTag = new();
    private readonly TextBlock _fileEditorZoom = new();
    private readonly TextBlock _fileEditorStatus = new();
    private Button? _fileEditorSave;
    private Button? _fileEditorReset;
    private DispatcherTimer? _fileEditorCheckTimer;
    private List<EditorFile> _fileEditorFiles = [];
    private int _fileEditorLineCount = 1;
    private double _fileEditorOffset;
    private double _fileEditorViewport;
    private const double EditorTextPaddingTop = 10;

    private bool FileEditorDirty => _fileEditorPath is not null && _fileEditorText.Text != _fileEditorOriginal;

    private Grid? _fileEditorReturnScreen;
    private string _fileEditorReturnTitle = "Моды";

    private void OpenModInFileEditor(ModEntry mod)
    {
        string? file = Directory.Exists(mod.FolderPath)
            ? Directory.GetFiles(mod.FolderPath).FirstOrDefault(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            : null;
        if (file is null)
        {
            _modsStrategyNote = $"У мода «{mod.Name}» нет файлов для редактирования.";
            if (ModsStrategyListScreen.Visibility == Visibility.Visible) RenderModsStrategies();
            return;
        }
        var current = new[] { ModsHomeScreen, ModsStrategyListScreen }.FirstOrDefault(g => g.Visibility == Visibility.Visible);
        if (current is not null)
        {
            _fileEditorReturnScreen = current;
            _fileEditorReturnTitle = ModsHeaderTitle.Text;
        }
        ConfirmLeaveEditorFile(() => ShowFileEditor(file));
    }

    private bool LeaveFileEditorToReturnScreen()
    {
        if (_fileEditorReturnScreen is not { } target) return false;
        _fileEditorReturnScreen = null;
        ShowModsSubScreen(target, _fileEditorReturnTitle);
        if (target == ModsStrategyListScreen) RenderModsStrategies();
        else if (target == ModsHomeScreen)
        {
            _modsHomeActiveShown = null;
            RenderModsHome();
        }
        PlayEnterAnimation(target, 12, 0.28);
        return true;
    }

    private void ShowFileEditor(string? openPath = null)
    {
        BuildFileEditor();
        ShowModsSubScreen(ModsFileEditorScreen, "Редактор файлов");
        RefreshFileEditorList();
        if (openPath is not null && File.Exists(openPath))
        {
            var target = _fileEditorFiles.FirstOrDefault(f => string.Equals(f.Path, openPath, StringComparison.OrdinalIgnoreCase))
                ?? new EditorFile("ФАЙЛ", Path.GetFileName(openPath), null, openPath, openPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
            OpenEditorFile(target);
        }
        else if (_fileEditorPath is null || !File.Exists(_fileEditorPath))
        {
            var first = _fileEditorFiles.FirstOrDefault(f => Path.GetFileName(f.Path).Equals("list-general.txt", StringComparison.OrdinalIgnoreCase))
                ?? _fileEditorFiles.FirstOrDefault();
            if (first is not null) OpenEditorFile(first);
            else ShowEditorEmpty();
        }
        PlayEnterAnimation(ModsFileEditorScreen, 12, 0.28);
    }

    private void BuildFileEditor()
    {
        if (_fileEditorBuilt) return;
        _fileEditorBuilt = true;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        var listScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _fileEditorList };
        UseThinScrollBars(listScroll);
        _fileEditorList.Margin = new Thickness(0, 0, 0, 6);
        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition());
        left.Children.Add(EditorSearchBox());
        Grid.SetRow(listScroll, 1);
        left.Children.Add(listScroll);
        root.Children.Add(EditorCard(left, new Thickness(4)));

        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition());
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid { Margin = new Thickness(14, 8, 8, 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _fileEditorName.FontFamily = (FontFamily)FindResource("FontText");
        _fileEditorName.FontSize = 14;
        _fileEditorName.FontWeight = FontWeights.SemiBold;
        _fileEditorName.Foreground = (Brush)FindResource("BrushTextPrimary");
        _fileEditorName.TextTrimming = TextTrimming.CharacterEllipsis;
        _fileEditorName.VerticalAlignment = VerticalAlignment.Center;
        nameRow.Children.Add(_fileEditorName);
        _fileEditorTag.Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26));
        _fileEditorTag.CornerRadius = new CornerRadius(8);
        _fileEditorTag.Padding = new Thickness(8, 2, 8, 3);
        _fileEditorTag.Margin = new Thickness(10, 0, 0, 0);
        _fileEditorTag.VerticalAlignment = VerticalAlignment.Center;
        _fileEditorTag.Visibility = Visibility.Collapsed;
        _fileEditorTag.Child = FaqText("изменён", 11.5, primary: false);
        nameRow.Children.Add(_fileEditorTag);
        header.Children.Add(nameRow);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(EditorIconButton("LucideMinus", "Уменьшить текст", () => SetEditorZoom(_fileEditorFontSize - 1)));
        _fileEditorZoom.FontFamily = (FontFamily)FindResource("FontText");
        _fileEditorZoom.FontSize = 12.5;
        _fileEditorZoom.Foreground = (Brush)FindResource("BrushTextSecondary");
        _fileEditorZoom.VerticalAlignment = VerticalAlignment.Center;
        _fileEditorZoom.TextAlignment = TextAlignment.Center;
        _fileEditorZoom.Width = 44;
        tools.Children.Add(_fileEditorZoom);
        tools.Children.Add(EditorIconButton("LucidePlus", "Увеличить текст", () => SetEditorZoom(_fileEditorFontSize + 1)));
        tools.Children.Add(EditorIconButton("LucideFolderOpen", "Показать файл в проводнике", OpenEditorFileLocation));
        Grid.SetColumn(tools, 1);
        header.Children.Add(tools);
        right.Children.Add(header);

        var mono = new FontFamily("Cascadia Mono, Consolas");
        _fileEditorGutter.FontFamily = mono;
        _fileEditorGutter.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x52, 0x52, 0x5B));
        _fileEditorGutter.TextAlignment = TextAlignment.Right;
        _fileEditorGutter.Padding = new Thickness(10, 0, 10, 0);
        _fileEditorGutter.RenderTransform = _fileEditorGutterShift;
        _fileEditorGutter.MinWidth = 44;
        var gutterHost = new Grid { ClipToBounds = true, Children = { _fileEditorGutter } };

        _fileEditorText.FontFamily = mono;
        _fileEditorText.Background = Brushes.Transparent;
        _fileEditorText.BorderThickness = new Thickness(0);
        _fileEditorText.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xE4, 0xE4, 0xE7));
        _fileEditorText.CaretBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5));
        _fileEditorText.SelectionBrush = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x52, 0x52, 0x5B));
        _fileEditorText.AcceptsReturn = true;
        _fileEditorText.AcceptsTab = true;
        _fileEditorText.TextWrapping = TextWrapping.NoWrap;
        _fileEditorText.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _fileEditorText.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _fileEditorText.Padding = new Thickness(0, 10, 10, 10);
        UseThinScrollBars(_fileEditorText);
        WindowChrome.SetIsHitTestVisibleInChrome(_fileEditorText, true);
        _fileEditorText.TextChanged += (_, _) => OnEditorTextChanged();
        _fileEditorText.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            _fileEditorOffset = e.VerticalOffset;
            _fileEditorViewport = e.ViewportHeight;
            UpdateEditorGutter();
        }));
        _fileEditorText.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            SetEditorZoom(_fileEditorFontSize + (e.Delta > 0 ? 1 : -1));
            e.Handled = true;
        };
        _fileEditorText.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SaveEditorFile();
                e.Handled = true;
            }
        };

        var textGrid = new Grid();
        textGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        textGrid.ColumnDefinitions.Add(new ColumnDefinition());
        textGrid.Children.Add(gutterHost);
        Grid.SetColumn(_fileEditorText, 1);
        textGrid.Children.Add(_fileEditorText);
        var textBox = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x16, 0x16, 0x16)), CornerRadius = new CornerRadius(16),
            BorderBrush = (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1), Child = textGrid
        };
        Grid.SetRow(textBox, 1);
        right.Children.Add(textBox);

        var footer = new Grid { Margin = new Thickness(12, 8, 6, 6), MinHeight = 32 };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _fileEditorStatus.FontFamily = (FontFamily)FindResource("FontText");
        _fileEditorStatus.FontSize = 12.5;
        _fileEditorStatus.Foreground = (Brush)FindResource("BrushTextSecondary");
        _fileEditorStatus.VerticalAlignment = VerticalAlignment.Center;
        _fileEditorStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        footer.Children.Add(_fileEditorStatus);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _fileEditorSave = EditorPill("Сохранить", "PillButton", SaveEditorFile);
        _fileEditorReset = EditorPill("Сбросить", "OutlinePillButton", ResetEditorFile);
        buttons.Children.Add(_fileEditorSave);
        buttons.Children.Add(_fileEditorReset);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);
        Grid.SetRow(footer, 2);
        right.Children.Add(footer);

        var rightCard = EditorCard(right, new Thickness(4));
        Grid.SetColumn(rightCard, 2);
        root.Children.Add(rightCard);

        ModsFileEditorScreen.Children.Add(new Grid { Margin = new Thickness(0, 0, 6, 20), Children = { root } });

        _fileEditorCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _fileEditorCheckTimer.Tick += (_, _) =>
        {
            _fileEditorCheckTimer.Stop();
            UpdateEditorStatus();
        };
        SetEditorZoom(EditorBaseFontSize);
    }

    private string _fileEditorQuery = "";

    private void UseThinScrollBars(FrameworkElement element)
    {
        element.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = FindResource("ThinScrollBar");
        element.Resources[System.Windows.SystemColors.ControlBrushKey] = Brushes.Transparent;
    }

    private Border EditorSearchBox()
    {
        var search = CreateSearchBox("Поиск файла", compact: true, query =>
        {
            _fileEditorQuery = query;
            RefreshFileEditorList();
        }, new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x16, 0x16, 0x16)));
        search.Margin = new Thickness(0, 0, 0, 2);
        return search;
    }

    private Border EditorCard(UIElement child, Thickness padding)
    {
        var card = new Border
        {
            Background = (Brush)FindResource("BrushSurface"), BorderBrush = (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = padding, Child = child
        };
        AddCardGlow(card, GrayTileGlow());
        return card;
    }

    private Button EditorIconButton(string icon, string tooltip, Action onClick)
    {
        var btn = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, ToolTip = tooltip, Content = FaqIcon(icon, 16) };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button EditorPill(string text, string style, Action onClick)
    {
        var btn = new Button { Style = (Style)FindResource(style), Margin = new Thickness(8, 0, 0, 0) };
        btn.Content = new TextBlock { Text = text };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void SetEditorZoom(double size)
    {
        _fileEditorFontSize = Math.Clamp(size, 9, 28);
        _fileEditorText.FontSize = _fileEditorFontSize;
        _fileEditorGutter.FontSize = _fileEditorFontSize;
        CountEditorLines();
        UpdateEditorGutter();
        _fileEditorZoom.Text = $"{Math.Round(_fileEditorFontSize / EditorBaseFontSize * 100)}%";
    }

    private List<EditorFile> CollectEditorFiles()
    {
        var files = new List<EditorFile>();
        void AddDir(string group, string dir, string pattern, bool domainList)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, pattern).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                if (Path.GetFileName(file).Equals("service.bat", StringComparison.OrdinalIgnoreCase)) continue;
                files.Add(new EditorFile(group, Path.GetFileName(file), null, file, domainList));
            }
        }
        AddDir("СПИСКИ ZAPRET", Path.Combine(ZapretRoot, "lists"), "*.txt", true);
        AddDir("СТРАТЕГИИ", ZapretRoot, "*.bat", false);

        foreach (var mod in _allMods.Where(m => m.Type != ModType.Build).OrderBy(m => m.Type).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!Directory.Exists(mod.FolderPath)) continue;
            foreach (var file in Directory.GetFiles(mod.FolderPath).Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
                files.Add(new EditorFile("МОДЫ", mod.Name, Path.GetFileName(file), file, mod.Type == ModType.List && file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)));
        }

        var hostsPath = ModActivator.GetSystemHostsPath();
        if (File.Exists(hostsPath))
            files.Add(new EditorFile("СИСТЕМА", "hosts", "системный файл Windows", hostsPath, false));
        return files;
    }

    private void RefreshFileEditorList()
    {
        _fileEditorFiles = CollectEditorFiles();
        _fileEditorList.Children.Clear();
        string? group = null;
        int shown = 0;
        foreach (var file in _fileEditorFiles)
        {
            if (_fileEditorQuery.Length > 0
                && !file.Title.Contains(_fileEditorQuery, StringComparison.CurrentCultureIgnoreCase)
                && !(file.Subtitle?.Contains(_fileEditorQuery, StringComparison.CurrentCultureIgnoreCase) ?? false))
                continue;
            shown++;
            if (file.Group != group)
            {
                group = file.Group;
                var label = FaqText(group, 11.5, primary: false);
                label.FontWeight = FontWeights.SemiBold;
                label.Margin = new Thickness(12, _fileEditorList.Children.Count == 0 ? 10 : 14, 0, 4);
                _fileEditorList.Children.Add(label);
            }
            _fileEditorList.Children.Add(EditorFileRow(file));
        }
        if (_fileEditorFiles.Count == 0)
            _fileEditorList.Children.Add(ConnNote("Файлов Zapret не найдено. Установите Zapret на главном экране."));
        else if (shown == 0)
            _fileEditorList.Children.Add(ConnNote("Ничего не найдено."));
    }

    private Grid EditorFileRow(EditorFile file)
    {
        bool selected = string.Equals(file.Path, _fileEditorPath, StringComparison.OrdinalIgnoreCase);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = FaqText(file.Title, 13, primary: true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        text.Children.Add(title);
        if (file.Subtitle is not null)
        {
            var sub = FaqText(file.Subtitle, 11.5, primary: false, top: 1);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(sub);
        }

        var btn = new Button { Style = (Style)FindResource("FaqRowButton"), Content = text, MinHeight = file.Subtitle is null ? 34 : 44, ToolTip = file.Path };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) =>
        {
            if (string.Equals(file.Path, _fileEditorPath, StringComparison.OrdinalIgnoreCase)) return;
            ConfirmLeaveEditorFile(() => OpenEditorFile(file));
        };

        var host = new Grid();
        if (selected)
            host.Children.Add(new Border { Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(16), IsHitTestVisible = false });
        host.Children.Add(btn);
        return host;
    }

    private void ConfirmLeaveEditorFile(Action proceed)
    {
        if (!FileEditorDirty)
        {
            proceed();
            return;
        }
        ShowConfirmDialog("Несохранённые изменения",
            $"В «{Path.GetFileName(_fileEditorPath)}» есть несохранённые изменения. Выйти без сохранения?",
            ok => { if (ok) proceed(); },
            confirmText: "Не сохранять", confirmIsDestructive: true);
    }

    private void OpenEditorFile(EditorFile file)
    {
        try
        {
            string text = File.ReadAllText(file.Path, Encoding.UTF8);
            _fileEditorPath = file.Path;
            _fileEditorOriginal = text;
            _fileEditorLoading = true;
            _fileEditorText.Text = text;
            _fileEditorLoading = false;
            _fileEditorText.ScrollToHome();
            _fileEditorOffset = 0;
            _fileEditorText.IsReadOnly = false;
            _fileEditorName.Text = file.Subtitle is null ? file.Title : $"{file.Title} · {file.Subtitle}";
            CountEditorLines();
            UpdateEditorGutter();
            UpdateEditorState();
            UpdateEditorStatus();
        }
        catch (Exception ex)
        {
            _fileEditorStatus.Text = $"Не удалось открыть файл: {ex.Message}";
            AppendLog($"Редактор: не удалось открыть {file.Path}: {ex.Message}", "error");
        }
        RefreshFileEditorList();
    }

    private void ShowEditorEmpty()
    {
        _fileEditorPath = null;
        _fileEditorOriginal = "";
        _fileEditorLoading = true;
        _fileEditorText.Text = "";
        _fileEditorLoading = false;
        _fileEditorText.IsReadOnly = true;
        _fileEditorName.Text = "Файл не выбран";
        _fileEditorStatus.Text = "";
        CountEditorLines();
        UpdateEditorGutter();
        UpdateEditorState();
    }

    private void OnEditorTextChanged()
    {
        if (_fileEditorLoading) return;
        CountEditorLines();
        UpdateEditorGutter();
        UpdateEditorState();
        _fileEditorCheckTimer?.Stop();
        _fileEditorCheckTimer?.Start();
    }

    private void CountEditorLines()
    {
        int lines = 1;
        foreach (char c in _fileEditorText.Text)
            if (c == '\n') lines++;
        _fileEditorLineCount = lines;
        _fileEditorGutter.MinWidth = 20 + 8 * Math.Max(2, lines.ToString().Length) * _fileEditorFontSize / EditorBaseFontSize;
    }

    private void UpdateEditorGutter()
    {
        double lineHeight = _fileEditorText.FontFamily.LineSpacing * _fileEditorFontSize;
        if (lineHeight <= 0) return;
        int first = Math.Max(0, (int)Math.Floor((_fileEditorOffset - EditorTextPaddingTop) / lineHeight));
        double viewport = _fileEditorViewport > 0 ? _fileEditorViewport : 600;
        int last = Math.Min(_fileEditorLineCount, first + (int)Math.Ceiling(viewport / lineHeight) + 2);
        var builder = new StringBuilder(Math.Max(1, last - first) * 6);
        for (int i = first + 1; i <= last; i++)
        {
            if (i > first + 1) builder.Append('\n');
            builder.Append(i);
        }
        _fileEditorGutter.LineHeight = lineHeight;
        _fileEditorGutter.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _fileEditorGutter.Text = builder.ToString();
        _fileEditorGutterShift.Y = EditorTextPaddingTop + first * lineHeight - _fileEditorOffset;
    }

    private void UpdateEditorState()
    {
        bool dirty = FileEditorDirty;
        _fileEditorTag.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        if (_fileEditorSave is not null) _fileEditorSave.IsEnabled = dirty;
        if (_fileEditorReset is not null) _fileEditorReset.IsEnabled = dirty;
    }

    private void UpdateEditorStatus()
    {
        if (_fileEditorPath is null)
        {
            _fileEditorStatus.Text = "";
            return;
        }
        var file = _fileEditorFiles.FirstOrDefault(f => string.Equals(f.Path, _fileEditorPath, StringComparison.OrdinalIgnoreCase));
        int lineCount = _fileEditorText.Text.Split('\n').Count(l => l.Trim().Length > 0);
        if (file is null || !file.IsDomainList)
        {
            _fileEditorStatus.Foreground = (Brush)FindResource("BrushTextSecondary");
            _fileEditorStatus.Text = $"Строк: {lineCount}";
            return;
        }

        string zapretSyntaxFree = string.Join('\n', _fileEditorText.Text.Split('\n').Select(line => line.TrimStart().StartsWith('^') ? line.TrimStart()[1..] : line));
        var report = DomainListValidator.Validate(zapretSyntaxFree);
        if (report.Issues.Count == 0)
        {
            _fileEditorStatus.Foreground = (Brush)FindResource("BrushTextSecondary");
            _fileEditorStatus.ToolTip = null;
            _fileEditorStatus.Text = $"Записей: {report.ValidCount} · ошибок нет";
            return;
        }
        var first = report.Issues[0];
        string more = report.Issues.Count > 1 ? $" · ещё {report.Issues.Count - 1}" : "";
        _fileEditorStatus.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08));
        _fileEditorStatus.Text = $"Строка {first.Line}: {first.Message}{more}";
        _fileEditorStatus.ToolTip = string.Join("\n", report.Issues.Take(20).Select(i => $"Строка {i.Line}: {i.Message}"));
    }

    private void SaveEditorFile()
    {
        if (_fileEditorPath is null || !FileEditorDirty) return;
        string path = _fileEditorPath;
        try
        {
            File.WriteAllText(path, _fileEditorText.Text, EditorEncoding);
            _fileEditorOriginal = _fileEditorText.Text;
            UpdateEditorState();

            var editedMod = _allMods.FirstOrDefault(m => path.StartsWith(m.FolderPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            string? applyError = null;
            if (editedMod is { IsActive: true, Type: ModType.List })
            {
                var (ok, error) = ModActivator.ApplyListModsToAll(_allMods.Where(m => m.Type == ModType.List).ToList());
                if (!ok) applyError = error;
                else _listsDirty = true;
            }
            else if (editedMod is { IsActive: true, Type: ModType.Hosts })
            {
                var (ok, error) = ModActivator.ApplyHostsMods(_allMods.Where(m => m.Type == ModType.Hosts).ToList());
                if (!ok) applyError = error;
            }
            else if (editedMod is { IsActive: true, Type: ModType.Strategy })
            {
                SyncActiveStrategyMods();
            }
            else if (path.StartsWith(Path.Combine(ZapretRoot, "lists"), StringComparison.OrdinalIgnoreCase))
            {
                _listsDirty = true;
            }

            _fileEditorStatus.Foreground = applyError is null ? DiagGreen : DiagRed;
            _fileEditorStatus.Text = applyError is null
                ? $"Сохранено: {Path.GetFileName(path)}{(_listsDirty ? " · перезапустите Zapret, чтобы списки заработали" : "")}"
                : $"Сохранено, но не применилось: {applyError}";
            AppendLog($"Редактор: сохранён {Path.GetFileName(path)}", "ok");
        }
        catch (Exception ex)
        {
            _fileEditorStatus.Foreground = DiagRed;
            _fileEditorStatus.Text = $"Не удалось сохранить: {ex.Message}";
            AppendLog($"Редактор: не удалось сохранить {path}: {ex.Message}", "error");
        }
    }

    private void ResetEditorFile()
    {
        if (!FileEditorDirty) return;
        _fileEditorLoading = true;
        _fileEditorText.Text = _fileEditorOriginal;
        _fileEditorLoading = false;
        CountEditorLines();
        UpdateEditorGutter();
        UpdateEditorState();
        UpdateEditorStatus();
    }

    private void OpenEditorFileLocation()
    {
        if (_fileEditorPath is null || !File.Exists(_fileEditorPath)) return;
        try
        {
            Process.Start("explorer.exe", $"/select,\"{_fileEditorPath}\"");
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось открыть папку: {ex.Message}", "error");
        }
    }

    private void ModsEditorNewFile_Click(object sender, RoutedEventArgs e)
    {
        ConfirmLeaveEditorFile(() =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Новый файл Zapret",
                Filter = "Список доменов (*.txt)|*.txt|Стратегия (*.bat)|*.bat",
                InitialDirectory = Directory.Exists(Path.Combine(ZapretRoot, "lists")) ? Path.Combine(ZapretRoot, "lists") : ZapretRoot,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog() != true) return;
            try
            {
                File.WriteAllText(dialog.FileName, "", EditorEncoding);
                RefreshFileEditorList();
                var created = _fileEditorFiles.FirstOrDefault(f => string.Equals(f.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase))
                    ?? new EditorFile("ФАЙЛ", Path.GetFileName(dialog.FileName), null, dialog.FileName, dialog.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
                OpenEditorFile(created);
            }
            catch (Exception ex)
            {
                AppendLog($"Не удалось создать файл: {ex.Message}", "error");
            }
        });
    }
}
