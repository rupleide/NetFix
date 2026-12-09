using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using NetFix.Services;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Path = System.Windows.Shapes.Path;

namespace NetFix;

public partial class MainWindow
{

    private bool _soundDetailsOpen;
    private bool _soundSetupOpen;
    private int _dialogLayerCount;

    private void TrackDialogSounds()
    {
        _dialogLayerCount = MainGrid.Children.Count;
        var baseLayers = new HashSet<UIElement>(MainGrid.Children.OfType<UIElement>());
        var seenLayers = new HashSet<UIElement>();
        MainGrid.LayoutUpdated += (_, _) =>
        {
            int count = MainGrid.Children.Count;
            foreach (UIElement child in MainGrid.Children)
            {
                if (baseLayers.Contains(child) || !seenLayers.Add(child)) continue;
                if (System.Windows.Controls.Panel.GetZIndex(child) == 0)
                    System.Windows.Controls.Panel.SetZIndex(child, 100);
                if (child is FrameworkElement layer) PlayDialogLayerEnter(layer);
            }
            if (seenLayers.Count > 0) seenLayers.RemoveWhere(layer => !MainGrid.Children.Contains(layer));
            if (count == _dialogLayerCount) return;
            SoundService.Play(count > _dialogLayerCount ? UiSound.PanelOpen : UiSound.PanelClose);
            _dialogLayerCount = count;
        };
    }

    private static bool IsDialogCard(FrameworkElement layer) =>
        !double.IsNaN(layer.Width) || !double.IsInfinity(layer.MaxWidth)
        || layer.HorizontalAlignment != HorizontalAlignment.Stretch || layer.VerticalAlignment != VerticalAlignment.Stretch;

    private static void PlayDialogLayerEnter(FrameworkElement layer)
    {
        if (layer.HasAnimatedProperties) return;
        if (IsDialogCard(layer) && (layer.RenderTransform is null || layer.RenderTransform.Value.IsIdentity))
        {
            PlayEnterAnimation(layer, 14, 0.26);
            return;
        }
        layer.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.18))
        {
            EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
        });
        if (layer is Border { Child: FrameworkElement card } && IsDialogCard(card) && !card.HasAnimatedProperties
            && (card.RenderTransform is null || card.RenderTransform.Value.IsIdentity))
            PlayEnterAnimation(card, 14, 0.26);
    }

    private void RemoveLayerAnimated(System.Windows.Controls.Panel parent, UIElement? layer)
    {
        if (layer is null || !parent.Children.Contains(layer)) return;
        layer.IsHitTestVisible = false;
        if (layer.IsKeyboardFocusWithin) System.Windows.Input.Keyboard.ClearFocus();
        if (layer is FrameworkElement element) element.Focusable = false;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromSeconds(0.12))
        {
            EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => parent.Children.Remove(layer);
        layer.BeginAnimation(OpacityProperty, fade);
    }

    private void ShowContentLayer(FrameworkElement overlay)
    {
        if (System.Windows.Controls.Panel.GetZIndex(overlay) == 0) System.Windows.Controls.Panel.SetZIndex(overlay, 100);
        ContentGrid.Children.Add(overlay);
        PlayDialogLayerEnter(overlay);
    }

    private static readonly (UiSound Sound, string Title)[] SoundRows =
    [
        (UiSound.Hover, "Наведение"),
        (UiSound.Click, "Нажатие кнопки"),
        (UiSound.ToggleOn, "Тумблер включён"),
        (UiSound.ToggleOff, "Тумблер выключен"),
        (UiSound.Expand, "Раскрытие списка"),
        (UiSound.Collapse, "Сворачивание списка"),
        (UiSound.PanelOpen, "Открытие панели"),
        (UiSound.PanelClose, "Закрытие панели"),
        (UiSound.Disabled, "Нажатие на неактивную кнопку"),
        (UiSound.Typing, "Ввод текста"),
        (UiSound.Error, "Ошибка"),
        (UiSound.Success, "Успешное действие"),
        (UiSound.Completion, "Окончание проверки"),
        (UiSound.PowerOff, "Выключение обхода"),
    ];

    private void BuildUiSoundsPanel()
    {
        UiSoundsPanel.Children.Clear();

        var setup = new StackPanel();
        var packText = FaqText(PackTitle(SoundService.Pack), 12.5, primary: false);
        setup.Children.Add(SoundPickerRow("Набор звуков", packText,
            () => StepSoundPack(-1),
            () => SoundService.Preview(UiSound.Click),
            () => StepSoundPack(1)));
        setup.Children.Add(SoundVolumeRow());
        setup.Children.Add(PanelSoundStyleRow());

        var details = new StackPanel();
        _panelSoundRows.Clear();
        foreach (var (sound, title) in SoundRows)
        {
            var current = FaqText(SoundService.DisplayName(SoundService.GetChoice(sound)), 12.5, primary: false);
            var picker = SoundPickerRow(title, current,
                () => StepSoundChoice(sound, -1, current),
                () => SoundService.Preview(sound),
                () => StepSoundChoice(sound, 1, current));
            if (sound is UiSound.PanelOpen or UiSound.PanelClose) _panelSoundRows.Add(picker);
            details.Children.Add(picker);
        }
        DimPanelSoundRows(animate: false);
        var reset = new Button { Style = (Style)FindResource("OutlinePillButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 6, 0, 10) };
        reset.Content = new TextBlock { Text = "Вернуть стандартные звуки" };
        WindowChrome.SetIsHitTestVisibleInChrome(reset, true);
        reset.Click += (_, _) =>
        {
            SoundService.SetPack(SoundService.DefaultPack);
            SoundService.SetVolume(SoundService.DefaultVolume);
            SoundService.PanelsSwoosh = false;
            SaveSoundSettings();
            BuildUiSoundsPanel();
        };
        details.Children.Add(reset);

        var (detailsHeader, detailsHost) = SoundExpander("Звук каждого действия", "Наведение, кнопки, тумблеры, панели, ошибки…",
            details, () => _soundDetailsOpen, open => _soundDetailsOpen = open);
        setup.Children.Add(detailsHeader);
        setup.Children.Add(detailsHost);

        var (setupHeader, setupHost) = SoundExpander("Настроить звуки", null, setup, () => _soundSetupOpen, open => _soundSetupOpen = open);
        var branch = new Grid { ClipToBounds = true };
        branch.Children.Add(new Path
        {
            Data = Geometry.Parse("M 0 0 V 17 Q 0 23 6 23 H 14"),
            Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x3F, 0x3F, 0x46)), StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(21, 0, 0, 0), IsHitTestVisible = false
        });
        setupHeader.Margin = new Thickness(34, 0, 0, 0);
        branch.Children.Add(setupHeader);
        setupHost.Margin = new Thickness(34, 0, 0, 0);
        UiSoundsPanel.Children.Add(branch);
        UiSoundsPanel.Children.Add(setupHost);
    }

    private (Button Header, Grid Host) SoundExpander(string title, string? subtitle, UIElement content, Func<bool> isOpen, Action<bool> setOpen)
    {
        var host = new Grid { ClipToBounds = true, Children = { content } };
        AnimateExpander(host, isOpen(), animate: false);

        var turn = new RotateTransform(isOpen() ? 180 : 0);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText(title, subtitle is null ? 14 : 13.5, primary: true));
        if (subtitle is not null) text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 1));
        grid.Children.Add(text);
        var chevron = FaqChevron("LucideChevronDown", turn);
        Grid.SetColumn(chevron, 1);
        grid.Children.Add(chevron);

        var header = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(header, true);
        if (isOpen()) SetRowHoverSuppressed(header, true);
        header.Click += (_, _) =>
        {
            bool open = !isOpen();
            setOpen(open);
            SetRowHoverSuppressed(header, open);
            AnimateExpander(host, open, animate: true);
            var rotate = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
            rotate.KeyFrames.Add(new System.Windows.Media.Animation.SplineDoubleKeyFrame(open ? 180 : 0,
                System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3)), PanelOpenSpline));
            turn.BeginAnimation(RotateTransform.AngleProperty, rotate);
        };
        return (header, host);
    }

    private static string PackTitle(string id) => SoundService.Packs.FirstOrDefault(p => p.Id == id).Title ?? id;

    private void StepSoundPack(int direction)
    {
        var packs = SoundService.Packs;
        int index = 0;
        for (int i = 0; i < packs.Count; i++)
            if (packs[i].Id == SoundService.Pack) index = i;
        index = (index + direction + packs.Count) % packs.Count;
        SoundService.SetPack(packs[index].Id);
        SaveSoundSettings();
        BuildUiSoundsPanel();
        SoundService.Preview(UiSound.Click);
    }

    private readonly List<UIElement> _panelSoundRows = [];

    private void DimPanelSoundRows(bool animate)
    {
        bool ignored = !SoundService.PanelsSwoosh;
        double opacity = ignored ? 0.45 : 1;
        foreach (var row in _panelSoundRows)
        {
            row.IsEnabled = !ignored;
            row.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(opacity, TimeSpan.FromSeconds(animate ? 0.2 : 0)));
        }
    }

    private CheckBox PanelSoundStyleRow()
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText("Панели звучат «вжухом»", 13.5, primary: true));
        text.Children.Add(FaqText("Если выключить, панели и окна будут звучать как раскрытие списка", 12.5, primary: false, top: 1));

        var row = new CheckBox { Style = (Style)FindResource("SettingsSwitchRow"), Content = text, IsChecked = SoundService.PanelsSwoosh };
        WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.Click += (_, _) =>
        {
            SoundService.PanelsSwoosh = row.IsChecked == true;
            SaveSoundSettings();
            SoundService.Preview(UiSound.PanelOpen);
            DimPanelSoundRows(animate: true);
        };
        return row;
    }

    private static string VolumeLabel() => $"{Math.Round(SoundService.Volume * 100)} %";

    private Grid SoundVolumeRow()
    {
        var row = new Grid { MinHeight = 44, Margin = new Thickness(10, 2, 10, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText("Громкость", 13.5, primary: true));
        var value = FaqText(VolumeLabel(), 12.5, primary: false, top: 1);
        text.Children.Add(value);
        row.Children.Add(text);

        var slider = new Slider
        {
            Style = (Style)FindResource("SettingsSlider"),
            Minimum = 0, Maximum = 1, SmallChange = 0.05, LargeChange = 0.1,
            IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center,
            Value = SoundService.Volume
        };
        WindowChrome.SetIsHitTestVisibleInChrome(slider, true);
        SoundService.MuteClick(slider);
        slider.ValueChanged += (_, e) =>
        {
            SoundService.SetVolume(Math.Round(e.NewValue, 2));
            value.Text = VolumeLabel();
        };
        slider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            SaveSoundSettings();
            SoundService.Preview(UiSound.Click);
        };
        slider.LostKeyboardFocus += (_, _) => SaveSoundSettings();
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);
        return row;
    }

    private void StepSoundChoice(UiSound sound, int direction, TextBlock label)
    {
        var options = new List<string> { SoundService.NoSound };
        options.AddRange(SoundService.Catalog);
        int index = options.IndexOf(SoundService.GetChoice(sound));
        index = (index + direction + options.Count) % options.Count;
        SoundService.SetChoice(sound, options[index]);
        label.Text = SoundService.DisplayName(options[index]);
        SaveSoundSettings();
        SoundService.Preview(sound);
    }

    private void SaveSoundSettings()
    {
        _settings.UiSoundChoices = SoundService.ExportChoices();
        _settings.UiSoundsVolume = SoundService.Volume;
        _settings.UiSoundPack = SoundService.Pack;
        _settings.UiPanelsSwoosh = SoundService.PanelsSwoosh;
        SettingsService.Save(_settings);
    }

    private Grid SoundPickerRow(string title, TextBlock value, Action previous, Action play, Action next)
    {
        var row = new Grid { MinHeight = 44, Margin = new Thickness(10, 2, 6, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText(title, 13.5, primary: true));
        value.Margin = new Thickness(0, 1, 0, 0);
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        value.TextWrapping = TextWrapping.NoWrap;
        text.Children.Add(value);
        row.Children.Add(text);

        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(SoundIconButton("LucideChevronLeft", "Предыдущий", previous));
        buttons.Children.Add(SoundIconButton("LucideVolume2", "Послушать", play));
        buttons.Children.Add(SoundIconButton("LucideChevronRight", "Следующий", next));
        Grid.SetColumn(buttons, 1);
        row.Children.Add(buttons);
        return row;
    }

    private Button SoundIconButton(string geometryKey, string tooltip, Action onClick)
    {
        var icon = new Viewbox
        {
            Width = 16, Height = 16,
            Child = new Path
            {
                Data = (Geometry)FindResource(geometryKey), Width = 24, Height = 24,
                Stroke = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA)), StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            }
        };
        var btn = new Button { Style = (Style)FindResource("IconButton"), Width = 32, Height = 32, ToolTip = tooltip, Content = icon };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }
}
