using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using NetFix.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Panel = System.Windows.Controls.Panel;

namespace NetFix;

public partial class MainWindow
{
    private const double CarouselItemWidth = 260;
    private const double CarouselItemHeight = 146;
    private const double UnderGlowHalfHeight = 60;
    private const double CompactItemWidth = 168;
    private const double CompactItemHeight = 94;
    private readonly List<TrackCarousel> _activeCarousels = [];

    private sealed class TrackCarousel(MainWindow host)
    {
        private readonly List<(NoteMap Map, TrackTab Tab, Border View, ScaleTransform Scale, Border Dim)> _items = [];
        private Canvas _canvas = new();
        private TextBlock _title = new();
        private TextBlock _meta = new();
        private System.Windows.Controls.Image _underGlow = new();
        private bool _underGlowShown;
        private double _position;
        private double _target;
        private bool _animating;
        private double _itemWidth = CarouselItemWidth;
        private double _itemHeight = CarouselItemHeight;

        public Border Build(IReadOnlyList<(NoteMap Map, TrackTab Tab)> tracks, bool compact)
        {
            _itemWidth = compact ? CompactItemWidth : CarouselItemWidth;
            _itemHeight = compact ? CompactItemHeight : CarouselItemHeight;
            _canvas = new Canvas { Height = compact ? 104 : 166, Background = Brushes.Transparent };
            foreach (var (map, tab) in tracks)
            {
                var scale = new ScaleTransform(1, 1);
                int index = _items.Count;
                var face = host.CoverWithPlay(map, _itemHeight, compact ? 12 : 16, () =>
                {
                    if (DistanceOf(index) >= 0.5)
                    {
                        RotateTo(NearestPositionFor(index));
                        return;
                    }
                    host._trackTab = tab;
                    host.PlayTrack(map);
                }, out var setHover, large: !compact);
                face.Width = _itemWidth;
                var dim = new Border { CornerRadius = new CornerRadius(compact ? 12 : 16), Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0, 0, 0)), Opacity = 0, IsHitTestVisible = false };
                face.Children.Insert(1, dim);
                var view = new Border
                {
                    Width = _itemWidth, Height = _itemHeight, CornerRadius = new CornerRadius(compact ? 12 : 16),
                    BorderBrush = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                    Child = face, RenderTransform = scale, RenderTransformOrigin = new System.Windows.Point(0.5, 0.5), Cursor = Cursors.Hand,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 26, ShadowDepth = 10, Direction = 270, Opacity = NetFix.Services.ThemeService.IsLight ? 0.22 : 0.5 }
                };
                view.MouseEnter += (_, _) => setHover(true, DistanceOf(index) < 2.5);
                view.MouseWheel += (_, e) =>
                {
                    var playButton = face.Children.OfType<Button>().FirstOrDefault();
                    if (_items.Count < 2 || index != CurrentIndex || playButton is null || !playButton.IsMouseOver) return;
                    RotateTo(_target + (e.Delta > 0 ? -1 : 1));
                    e.Handled = true;
                };
                view.MouseLeave += (_, _) => setHover(false, false);
                NetFix.Services.SoundService.Wire(view, UIElement.MouseLeftButtonUpEvent);
                view.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (index == CurrentIndex && DistanceOf(index) < 0.15)
                    {
                        host._trackTab = tab;
                        host.PlayTrack(map);
                        return;
                    }
                    RotateTo(NearestPositionFor(index));
                };
                _items.Add((map, tab, view, scale, dim));
                _canvas.Children.Add(view);
            }
            _canvas.SizeChanged += (_, _) => Layout();
            _canvas.IsVisibleChanged += (_, e) => { if (e.NewValue is not true) Stop(); };

            var fade = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 0) };
            fade.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Argb(0, 0, 0, 0), 0));
            fade.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Argb(255, 0, 0, 0), 0.14));
            fade.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Argb(255, 0, 0, 0), 0.86));
            fade.GradientStops.Add(new GradientStop(NetFix.Services.ThemeService.Argb(0, 0, 0, 0), 1));
            fade.Freeze();
            _canvas.OpacityMask = fade;

            var previous = Arrow("LucideChevronLeft", "Предыдущий трек", -1);
            var next = Arrow("LucideChevronRight", "Следующий трек", 1);
            previous.HorizontalAlignment = HorizontalAlignment.Left;
            next.HorizontalAlignment = HorizontalAlignment.Right;
            if (_items.Count < 2) previous.Visibility = next.Visibility = Visibility.Hidden;
            _canvas.Margin = new Thickness(48, 0, 48, 0);

            var text = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(18, compact ? 0 : 2, 18, compact ? 10 : 14) };
            _title = host.FaqText("", compact ? 14.5 : 16, primary: true);
            _title.FontFamily = (System.Windows.Media.FontFamily)host.FindResource("FontAccent");
            _title.FontWeight = FontWeights.Bold;
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            _title.HorizontalAlignment = HorizontalAlignment.Center;
            text.Children.Add(_title);
            _meta = host.FaqText("", 12.5, primary: false, top: 2);
            _meta.HorizontalAlignment = HorizontalAlignment.Center;
            text.Children.Add(_meta);

            _underGlow = new System.Windows.Controls.Image
            {
                Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, -UnderGlowHalfHeight), IsHitTestVisible = false
            };
            UpdateCaption();
            return new Border
            {
                Background = (Brush)host.FindResource("BrushSurface"), BorderBrush = (Brush)host.FindResource("BrushBorder"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(20), Padding = new Thickness(4, compact ? 8 : 10, 4, 0),
                Child = new Grid { ClipToBounds = true, Children = { _underGlow, new StackPanel { Children = { _canvas, text } }, previous, next } }
            };
        }

        public void Stop()
        {
            if (!_animating) return;
            CompositionTarget.Rendering -= Animate;
            _animating = false;
        }

        private double DistanceOf(int index)
        {
            int count = _items.Count;
            double offset = ((index - _position) % count + count) % count;
            if (offset > count / 2.0) offset -= count;
            return Math.Abs(offset);
        }

        private int CurrentIndex
        {
            get
            {
                int count = _items.Count;
                return count == 0 ? 0 : ((int)Math.Round(_target) % count + count) % count;
            }
        }

        private double NearestPositionFor(int index)
        {
            int count = _items.Count;
            double delta = ((index - _target) % count + count) % count;
            if (delta > count / 2.0) delta -= count;
            return _target + delta;
        }

        private Button Arrow(string icon, string tooltip, int direction)
        {
            var button = new Button { Style = (Style)host.FindResource("IconButton"), Width = 36, Height = 36, ToolTip = tooltip, Content = host.FaqIcon(icon, 20), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Click += (_, _) => RotateTo(_target + direction);
            return button;
        }

        private void RotateTo(double target)
        {
            if (_items.Count == 0) return;
            _target = Math.Round(target);
            UpdateCaption();
            if (_animating) return;
            _animating = true;
            CompositionTarget.Rendering += Animate;
        }

        private void Animate(object? sender, EventArgs e)
        {
            _position += (_target - _position) * 0.18;
            if (Math.Abs(_target - _position) < 0.002 || !_canvas.IsVisible)
            {
                _position = _target;
                Stop();
            }
            Layout();
        }

        private void UpdateCaption()
        {
            if (_items.Count == 0) return;
            var current = _items[CurrentIndex];
            _title.Text = current.Map.Title ?? "Трек";
            _title.ToolTip = current.Map.Title;
            string source = current.Tab switch { TrackTab.Osu => "osu!", TrackTab.Mine => "Мой трек", _ => "NetFix" };
            _meta.Text = $"{source} · {current.Map.Notes?.Count ?? 0} нот · {current.Map.Bpm:0} BPM";
            _underGlow.Source = host.UnderGlow(host.CoverTint(current.Map));
            if (_underGlowShown)
                _underGlow.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(0.28)));
            _underGlowShown = true;
        }

        private void Layout()
        {
            double width = _canvas.ActualWidth, height = _canvas.ActualHeight;
            if (width <= 0) return;
            int count = _items.Count;
            double spacing = Math.Min(width * 0.23, _itemWidth * 0.75);
            for (int i = 0; i < count; i++)
            {
                double offset = i - _position;
                offset = ((offset % count) + count) % count;
                if (offset > count / 2.0) offset -= count;
                var (_, _, view, scale, dim) = _items[i];
                double distance = Math.Abs(offset);
                bool visible = distance <= 4.6;
                view.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
                if (!visible) continue;
                double size = 1 - Math.Min(distance, 4.6) * 0.14;
                scale.ScaleX = scale.ScaleY = size;
                double shift = Math.Sign(offset) * (1 - Math.Pow(0.6, distance)) / (1 - 0.6) * spacing * 0.78;
                Canvas.SetLeft(view, width / 2 + shift - _itemWidth / 2);
                Canvas.SetTop(view, (height - _itemHeight) / 2 - 2 - distance * 3);
                dim.Opacity = Math.Min(0.72, distance * 0.17);
                Panel.SetZIndex(view, 100 - (int)(distance * 10));
            }
        }
    }

    private Border BuildTrackCarousel(IReadOnlyList<(NoteMap Map, TrackTab Tab)> tracks)
    {
        foreach (var old in _activeCarousels) old.Stop();
        _activeCarousels.RemoveAll(c => true);
        var carousel = new TrackCarousel(this);
        _activeCarousels.Add(carousel);
        var card = carousel.Build(tracks, compact: false);
        AddCardGlow(card, GrayTileGlow());
        return card;
    }

    private Border BuildSectionCarousel(IReadOnlyList<(NoteMap Map, TrackTab Tab)> tracks)
    {
        foreach (var old in _activeCarousels) old.Stop();
        _activeCarousels.RemoveAll(c => true);
        var carousel = new TrackCarousel(this);
        _activeCarousels.Add(carousel);
        var card = carousel.Build(tracks, compact: true);
        AddCardGlow(card, GrayTileGlow());
        return card;
    }
}
