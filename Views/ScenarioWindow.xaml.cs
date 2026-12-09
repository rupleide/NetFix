using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ContextMenu = System.Windows.Controls.ContextMenu;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace NetFix.Views;

public partial class ScenarioWindow : Window
{
    public const int MaxSteps = 10;
    private const double NodeWidth = 156;
    private const double NodeHeight = 108;

    private enum FlowMode
    {
        Start,
        Stop,
        Trigger
    }

    private readonly AppSettings _settings;
    private List<PostStartAction>? _siteTarget;

    public ScenarioWindow(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        Loaded += (_, _) =>
        {
            Controls.CardGlow.Attach(WindowShell, this, Controls.CardGlow.SurfacePeak);
            Rebuild(null, -1);
            PlayEnter(Body);
        };
    }

    public static string DescribeSteps(int count) => count switch
    {
        0 => "только кнопка",
        _ when count % 100 is >= 11 and <= 14 => $"{count} шагов",
        _ when count % 10 == 1 => $"{count} шаг",
        _ when count % 10 is >= 2 and <= 4 => $"{count} шага",
        _ => $"{count} шагов"
    };

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (SiteOverlay.Visibility == Visibility.Visible) HideSiteOverlay();
        else Close();
    }

    private void Rebuild(List<PostStartAction>? animatedList, int animatedIndex)
    {
        BuildFlow(StartFlow, _settings.PostStartActions, FlowMode.Start, animatedList == _settings.PostStartActions ? animatedIndex : -1);
        BuildFlow(StopFlow, _settings.PostStopActions, FlowMode.Stop, animatedList == _settings.PostStopActions ? animatedIndex : -1);
        BuildFlow(TriggerFlow, _settings.AutoStartPrograms, FlowMode.Trigger, animatedList == _settings.AutoStartPrograms ? animatedIndex : -1);

        StopHint.Text = _settings.PostStopActions.Count == 0
            ? "Пока шагов нет, кнопка выключает всё. Добавьте шаги, и выключится только то, что в них."
            : "Кнопка выключит только то, что есть в шагах. Остальное продолжит работать.";
        CountText.Text = $"Включение: {DescribeSteps(_settings.PostStartActions.Count)}  ·  Выключение: {DescribeSteps(_settings.PostStopActions.Count)}  ·  Автозапуск: {_settings.AutoStartPrograms.Count}";
    }

    private void BuildFlow(WrapPanel flow, List<PostStartAction> steps, FlowMode mode, int animatedIndex)
    {
        flow.Children.Clear();
        if (mode == FlowMode.Trigger)
        {
            BuildTriggerFlow(flow, steps, animatedIndex);
            return;
        }
        flow.Children.Add(CreateStartNode(mode));

        for (int i = 0; i < steps.Count; i++)
        {
            flow.Children.Add(CreateArrow());
            var node = CreateStepNode(steps, steps[i]);
            flow.Children.Add(node);
            if (i == animatedIndex) PlayEnter(node);
        }

        if (steps.Count >= MaxSteps) return;
        flow.Children.Add(CreateArrow());
        var add = CreateAddNode(steps, mode);
        flow.Children.Add(add);
        if (animatedIndex >= 0) PlayEnter(add);
    }

    private void BuildTriggerFlow(WrapPanel flow, List<PostStartAction> steps, int animatedIndex)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            if (i > 0) flow.Children.Add(CreateOrLabel());
            var node = CreateStepNode(steps, steps[i]);
            flow.Children.Add(node);
            if (i == animatedIndex) PlayEnter(node);
        }

        if (steps.Count < MaxSteps)
        {
            if (steps.Count > 0) flow.Children.Add(CreateOrLabel());
            var add = CreateAddNode(steps, FlowMode.Trigger);
            flow.Children.Add(add);
            if (animatedIndex >= 0) PlayEnter(add);
        }

        flow.Children.Add(CreateArrow());
        var result = new Grid();
        result.Children.Add(IconTile("LucidePower", NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E)));
        result.Children.Add(TextBlock2("Включится обход", "если был выключен"));
        flow.Children.Add(CreateCard(result));
    }

    private FrameworkElement CreateOrLabel() => new Grid
    {
        Width = 36,
        Height = NodeHeight,
        Margin = new Thickness(0, 0, 0, 14),
        IsHitTestVisible = false,
        Children = { Centered(new TextBlock
        {
            Text = "или",
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A))
        }) }
    };

    private static TextBlock Label(string text, double size, bool primary, FontWeight weight, double top = 0) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = (Brush)System.Windows.Application.Current.FindResource(primary ? "BrushTextPrimary" : "BrushTextSecondary"),
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(0, top, 0, 0)
    };

    private Viewbox GlyphIcon(string key, double size, Color color) => new()
    {
        Width = size,
        Height = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource(key),
            Width = 24,
            Height = 24,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        }
    };

    private Border IconTile(string key, Color accent) => new()
    {
        Width = 36,
        Height = 36,
        CornerRadius = new CornerRadius(12),
        Background = new SolidColorBrush(Color.FromArgb(0x1F, accent.R, accent.G, accent.B)),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        Child = GlyphIcon(key, 20, accent)
    };

    private Border CreateCard(UIElement content) => new()
    {
        Width = NodeWidth,
        Height = NodeHeight,
        Background = (Brush)FindResource("BrushSurface"),
        BorderBrush = (Brush)FindResource("BrushBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(20),
        Padding = new Thickness(14, 12, 14, 12),
        Margin = new Thickness(0, 0, 0, 14),
        Child = content
    };

    private static TextBlock Centered(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center;
        return text;
    }

    private static StackPanel TextBlock2(string title, string caption) => new()
    {
        VerticalAlignment = VerticalAlignment.Bottom,
        Children = { Centered(Label(title, 13.5, true, FontWeights.SemiBold)), Centered(Label(caption, 12, false, FontWeights.Normal, 1)) }
    };

    private Border CreateStartNode(FlowMode mode)
    {
        var grid = new Grid();
        switch (mode)
        {
            case FlowMode.Start:
                grid.Children.Add(IconTile("LucidePower", NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E)));
                grid.Children.Add(TextBlock2("Большая кнопка", "включает обход"));
                break;
            case FlowMode.Stop:
                grid.Children.Add(IconTile("LucidePower", NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44)));
                grid.Children.Add(TextBlock2("Большая кнопка", "выключает"));
                break;
            default:
                grid.Children.Add(IconTile("LucideLayoutGrid", NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA)));
                grid.Children.Add(TextBlock2("Запуск программы", "любой из списка"));
                break;
        }
        return CreateCard(grid);
    }

    private Border CreateStepNode(List<PostStartAction> list, PostStartAction action)
    {
        var remove = new Button
        {
            Style = (Style)FindResource("IconButton"),
            ToolTip = "Убрать шаг",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -6, -8, 0),
            Content = GlyphIcon("LucideX", 14, NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5))
        };
        remove.Click += (_, _) => RemoveStep(list, action);

        var grid = new Grid();
        grid.Children.Add(IconTile(ScenarioSteps.IconKey(action.Kind), ScenarioSteps.Accent(action.Kind)));
        grid.Children.Add(remove);
        grid.Children.Add(TextBlock2(action.Title, ScenarioSteps.Caption(action.Kind)));
        var card = CreateCard(grid);
        card.ToolTip = action.Target.Length > 0 ? action.Target : action.Title;
        return card;
    }

    private FrameworkElement CreateArrow() => new Grid
    {
        Width = 36,
        Height = NodeHeight,
        Margin = new Thickness(0, 0, 0, 14),
        IsHitTestVisible = false,
        Children = { GlyphIcon("LucideArrowRight", 18, NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7A)) }
    };

    private Button CreateAddNode(List<PostStartAction> list, FlowMode mode)
    {
        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { GlyphIcon("LucidePlus", 20, NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA)), Centered(Label(mode == FlowMode.Trigger ? "Добавить программу" : "Добавить шаг", 13, true, FontWeights.SemiBold, 6)) }
        };
        var button = new Button
        {
            Style = (Style)FindResource("CardButton"),
            Width = NodeWidth,
            Height = NodeHeight,
            Margin = new Thickness(0, 0, 0, 14),
            Content = content
        };
        button.Click += (_, _) => OpenAddMenu(button, list, mode);
        return button;
    }

    private void OpenAddMenu(Button anchor, List<PostStartAction> list, FlowMode mode)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ActionMenu"),
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        void Item(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, Style = (Style)FindResource("ActionMenuItem"), IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        void Divider() => menu.Items.Add(new Separator { Style = (Style)FindResource("ActionMenuSeparator") });

        if (mode == FlowMode.Trigger)
        {
            Item("Discord", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.WatchProcess, Title = "Discord", Target = "Discord" }),
                !Contains(list, ScenarioStepKind.WatchProcess, "Discord"));
            Item("Telegram", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.WatchProcess, Title = "Telegram", Target = "Telegram" }),
                !Contains(list, ScenarioStepKind.WatchProcess, "Telegram"));
            Item("Другая программа…", () => AddWatchProgram(list));
        }
        else if (mode == FlowMode.Start)
        {
            Item("Открыть сайт…", () => ShowSiteOverlay(list));
            Item("Открыть программу…", () => AddProgram(list));
            Divider();
            Item("Запустить TgWsProxy", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.StartTgWsProxy, Title = "TgWsProxy" }),
                !Contains(list, ScenarioStepKind.StartTgWsProxy));
        }
        else
        {
            Item("Выключить Zapret", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.StopZapret, Title = "Zapret" }),
                !Contains(list, ScenarioStepKind.StopZapret));
            Item("Выключить TgWsProxy", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.StopTgWsProxy, Title = "TgWsProxy" }),
                !Contains(list, ScenarioStepKind.StopTgWsProxy));
            Divider();
            Item("Закрыть Discord", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.CloseProcess, Title = "Discord", Target = "Discord" }),
                !Contains(list, ScenarioStepKind.CloseProcess, "Discord"));
            Item("Закрыть Telegram", () => AddStep(list, new PostStartAction { Kind = ScenarioStepKind.CloseProcess, Title = "Telegram", Target = "Telegram" }),
                !Contains(list, ScenarioStepKind.CloseProcess, "Telegram"));
            Item("Закрыть другую программу…", () => AddCloseProgram(list));
        }
        NetFix.Controls.MenuToggle.Open(menu);
    }

    private static bool Contains(List<PostStartAction> list, ScenarioStepKind kind, string target = "") =>
        list.Any(step => step.Kind == kind && string.Equals(step.Target, target, StringComparison.OrdinalIgnoreCase));

    private void AddStep(List<PostStartAction> list, PostStartAction action)
    {
        if (Contains(list, action.Kind, action.Target)) return;
        list.Add(action);
        SettingsService.Save(_settings);
        Rebuild(list, list.Count - 1);
    }

    private void RemoveStep(List<PostStartAction> list, PostStartAction action)
    {
        if (!list.Remove(action)) return;
        SettingsService.Save(_settings);
        Rebuild(null, -1);
    }

    private string? PickProgram(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Программы и ярлыки (*.exe;*.lnk)|*.exe;*.lnk|Все файлы (*.*)|*.*"
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void AddProgram(List<PostStartAction> list)
    {
        if (PickProgram("Программа, которая откроется после запуска") is not { } file) return;
        AddStep(list, new PostStartAction { Kind = ScenarioStepKind.OpenProgram, Title = Path.GetFileNameWithoutExtension(file), Target = file });
    }

    private void AddWatchProgram(List<PostStartAction> list)
    {
        if (PickProgram("Программа, при запуске которой включится обход") is not { } file) return;
        string name = Path.GetFileNameWithoutExtension(file);
        AddStep(list, new PostStartAction { Kind = ScenarioStepKind.WatchProcess, Title = name, Target = name });
    }

    private void AddCloseProgram(List<PostStartAction> list)
    {
        if (PickProgram("Программа, которую нужно закрыть") is not { } file) return;
        string name = Path.GetFileNameWithoutExtension(file);
        AddStep(list, new PostStartAction { Kind = ScenarioStepKind.CloseProcess, Title = name, Target = name });
    }

    public static string? NormalizeSiteAddress(string text)
    {
        string value = text.Trim().Trim('"');
        if (value.Length == 0 || value.Any(char.IsWhiteSpace)) return null;
        if (!value.Contains("://", StringComparison.Ordinal)) value = "https://" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        return uri.Host.Contains('.') ? uri.AbsoluteUri : null;
    }

    private void ShowSiteOverlay(List<PostStartAction> list)
    {
        _siteTarget = list;
        SiteBox.Text = "";
        SiteError.Visibility = Visibility.Hidden;
        SiteOverlay.Visibility = Visibility.Visible;
        PlayEnter(SiteCard);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => SiteBox.Focus()));
    }

    private void HideSiteOverlay() => SiteOverlay.Visibility = Visibility.Collapsed;

    private void SiteOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HideSiteOverlay();

    private void SiteCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void SiteCancel_Click(object sender, RoutedEventArgs e) => HideSiteOverlay();

    private void SiteBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SiteAdd_Click(sender, e);
    }

    private void SiteAdd_Click(object sender, RoutedEventArgs e)
    {
        if (_siteTarget is null) return;
        if (NormalizeSiteAddress(SiteBox.Text) is not { } url)
        {
            SiteError.Text = "Введите адрес без пробелов, например web.telegram.org.";
            SiteError.Visibility = Visibility.Visible;
            SiteBox.Focus();
            return;
        }
        if (Contains(_siteTarget, ScenarioStepKind.OpenSite, url))
        {
            SiteError.Text = "Этот сайт уже есть в схеме.";
            SiteError.Visibility = Visibility.Visible;
            SiteBox.Focus();
            return;
        }
        HideSiteOverlay();
        AddStep(_siteTarget, new PostStartAction { Kind = ScenarioStepKind.OpenSite, Title = new Uri(url).Host, Target = url });
    }

    private static void PlayEnter(FrameworkElement element)
    {
        var ease = new KeySpline(0.32, 0.72, 0, 1);
        var shift = new TranslateTransform(0, 8);
        element.RenderTransform = shift;
        element.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.24)), ease) }
        });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(8, KeyTime.FromPercent(0)), new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.24)), ease) }
        });
    }
}
