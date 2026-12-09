using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetFix.Models;
using NetFix.Services;
using NetFix.Services.Mods;
using Color = System.Windows.Media.Color;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace NetFix.Views;

public partial class CreateModWindow : Window
{
    public ModEntry? CreatedEntry { get; private set; }

    private static readonly SolidColorBrush CounterIdle = new(NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A));
    private static readonly SolidColorBrush CounterWarning = new(NetFix.Services.ThemeService.Rgb(0xFB, 0x92, 0x3C));

    private readonly ModType _modType;
    private string? _selectedBatPath;
    private string? _selectedListFilePath;

    public CreateModWindow(ModType modType)
    {
        _modType = modType;
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        Height = modType == ModType.Strategy ? 600 : 720;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
        Controls.CardGlow.Attach(AboutCard, this);
        Controls.CardGlow.Attach(FileCard, this);

        if (_modType == ModType.Strategy)
        {
            SubtitleText.Text = " новая стратегия .bat";
            FileIcon.Data = (Geometry)FindResource("LucideLayers");
            FileTitle.Text = "Файл стратегии (.bat)";
            FileHint.Text = "Будет встроен в мод. Пользователи увидят предупреждение при импорте.";
        }
        else
        {
            bool hosts = _modType == ModType.Hosts;
            SubtitleText.Text = hosts ? " новый hosts-список" : " новый список доменов";
            FileIcon.Data = (Geometry)FindResource(hosts ? "LucideGlobe" : "LucideList");
            FileTitle.Text = hosts ? "Файл hosts" : "Файл списка";
            FileHint.Text = "Строки из файла и текст ниже будут объединены.";
            DomainsSection.Visibility = Visibility.Visible;
            if (hosts)
            {
                ListTitle.Text = "Записи";
                ListInstructionText.Text = "Формат: IP-адрес и домен, например 127.0.0.1 example.com";
            }
        }

        BuildIconPicker();
        AuthorBox.Text = Environment.UserName;
        VersionBox.Text = "1.0";
        NameBox.Focus();
    }

    private static readonly string?[] ModIcons =
    [
        null, "LucideGlobe", "LucideCloud", "LucideGamepad2", "LucideSwords", "LucideBot", "LucideSend",
        "LucideAtSign", "LucideSmartphone", "LucidePlay", "LucideDisc3", "LucideAudioWaveform", "LucideServer",
        "LucideMapPin", "LucideShield", "LucideZap", "LucideFeather", "LucideHeart", "LucideStar", "LucideGem"
    ];

    private readonly List<Border> _iconRings = [];
    private string? _selectedIcon;

    private void BuildIconPicker()
    {
        foreach (var key in ModIcons)
        {
            var ring = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Opacity = key == _selectedIcon ? 1 : 0
            };
            ring.SetResourceReference(Border.BorderBrushProperty, "BrushTextPrimary");

            var glyph = new System.Windows.Shapes.Path
            {
                Data = (Geometry)FindResource(key ?? "LucideShuffle"),
                Style = (Style)FindResource("NfIconPath")
            };
            var content = new Grid { Width = 34, Height = 34 };
            content.Children.Add(ring);
            content.Children.Add(new Viewbox
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = glyph
            });

            var button = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 34,
                Height = 34,
                Margin = new Thickness(0, 0, 4, 4),
                Content = content,
                ToolTip = key is null ? "Подобрать по названию" : null
            };
            button.Click += (_, _) => SelectIcon(key, ring);
            _iconRings.Add(ring);
            IconPicker.Children.Add(button);
        }
    }

    private void SelectIcon(string? key, Border chosen)
    {
        _selectedIcon = key;
        AboutIcon.Data = (Geometry)FindResource(key ?? "LucideTag");
        foreach (var ring in _iconRings)
            ring.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(
                ReferenceEquals(ring, chosen) ? 1 : 0, TimeSpan.FromSeconds(ReferenceEquals(ring, chosen) ? 0.12 : 0.1)));
    }

    private void VersionBox_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        foreach (char c in e.Text)
            if (!char.IsAsciiDigit(c))
                e.Handled = true;
    }

    private void VersionBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var digits = new string(VersionBox.Text.Where(char.IsAsciiDigit).Take(2).ToArray());
        var rebuilt = digits.Length switch
        {
            0 => "",
            1 => "v" + digits,
            _ => $"v{digits[0]}.{digits[1]}",
        };

        if (VersionBox.Text != rebuilt)
        {
            int caret = VersionBox.CaretIndex;
            VersionBox.Text = rebuilt;
            VersionBox.CaretIndex = Math.Clamp(caret, 0, rebuilt.Length);
        }
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCounter(NameCounter, NameBox, 18);

    private void AuthorBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCounter(AuthorCounter, AuthorBox, 9);

    private void DescBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCounter(DescCounter, DescBox, 90);

    private static void UpdateCounter(TextBlock counter, System.Windows.Controls.TextBox box, int warnFrom)
    {
        int length = box.Text.Length;
        counter.Text = $"{length} / {box.MaxLength}";
        counter.Foreground = length >= warnFrom ? CounterWarning : CounterIdle;
    }

    private void SelectFile_Click(object sender, RoutedEventArgs e)
    {
        if (_modType == ModType.Strategy) SelectBat();
        else SelectListFile();
    }

    private void SelectBat()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Batch files (*.bat)|*.bat",
            Title = "Выберите .bat файл стратегии",
        };

        if (dialog.ShowDialog() != true) return;
        _selectedBatPath = dialog.FileName;
        ShowSelectedFile(dialog.FileName);
    }

    private void SelectListFile()
    {
        var isHosts = _modType == ModType.Hosts;
        var dialog = new OpenFileDialog
        {
            Filter = isHosts ? "Hosts files (*.txt;hosts)|*.txt;hosts|Text files (*.txt)|*.txt" : "Text files (*.txt)|*.txt",
            Title = isHosts ? "Выберите файл списка Hosts" : "Выберите файл списка",
            InitialDirectory = isHosts ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc") : Path.Combine(NetFix.Services.ZapretPaths.ActiveRoot, "lists"),
        };

        if (dialog.ShowDialog() != true) return;
        _selectedListFilePath = dialog.FileName;
        ShowSelectedFile(dialog.FileName);
    }

    private void ShowSelectedFile(string path)
    {
        FileNameText.Text = Path.GetFileName(path);
        FileNameText.ToolTip = path;
        FileNameText.Foreground = (System.Windows.Media.Brush)FindResource("BrushTextPrimary");
        SelectFileBtn.Content = "Заменить";
    }

    private static string MergeListSources(string filePath, string typed)
    {
        var merged = DomainListImporter.ParseText(File.ReadAllText(filePath) + "\n" + typed);
        return string.Join("\n", merged.Split('\n', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private void CreateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            ShowValidationHint("Введите название мода");
            NameBox.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(VersionBox.Text))
        {
            ShowValidationHint("Введите версию");
            VersionBox.Focus();
            return;
        }

        if (_modType == ModType.Strategy && string.IsNullOrEmpty(_selectedBatPath))
        {
            ShowValidationHint("Выберите .bat файл стратегии");
            return;
        }

        if ((_modType == ModType.List || _modType == ModType.Hosts) && string.IsNullOrEmpty(_selectedListFilePath))
        {
            ShowValidationHint(_modType == ModType.Hosts ? "Выберите файл списка Hosts" : "Выберите файл списка");
            return;
        }

        string? listContent = null;
        if (_modType == ModType.List || _modType == ModType.Hosts)
        {
            try
            {
                listContent = MergeListSources(_selectedListFilePath!, ListTextBox.Text);
            }
            catch (Exception ex)
            {
                ShowValidationHint($"Не удалось прочитать файл: {ex.Message}");
                return;
            }

            if (listContent.Length == 0)
            {
                ShowValidationHint(_modType == ModType.Hosts ? "Добавьте хотя бы одну запись" : "Добавьте хотя бы один домен");
                ListTextBox.Focus();
                return;
            }
        }

        ValidationHint.BeginAnimation(OpacityProperty, null);
        ValidationHint.Opacity = 0;

        var description = DescBox.Text;
        if (description.Length > 100)
            description = description[..100];

        var settings = SettingsService.Load();
        var activeStrategy = settings.ActiveStrategyMods ?? [];
        var activeLists = settings.ActiveListMods ?? [];
        var activeHosts = settings.ActiveHostsMods ?? [];

        var targetFile = (_modType == ModType.List || _modType == ModType.Hosts) && !string.IsNullOrEmpty(_selectedListFilePath)
            ? Path.GetFileName(_selectedListFilePath)
            : null;

        try
        {
            CreatedEntry = ModPackager.CreateNewMod(
                NameBox.Text.Trim(),
                AuthorBox.Text.Trim(),
                VersionBox.Text.Trim(),
                description,
                _modType,
                _selectedBatPath,
                _selectedListFilePath,
                listContent,
                activeStrategy,
                activeLists,
                activeHosts,
                targetFile,
                _selectedIcon
            );
        }
        catch (Exception ex)
        {
            ShowValidationHint(ex.Message);
            return;
        }

        DialogResult = true;
        Close();
    }

    private void ShowValidationHint(string message)
    {
        ValidationHint.Text = message;
        ValidationHint.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => DragMove();
    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseBtn_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
}
