using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace NetFix;

public partial class MainWindow
{
    private const double CropFrameWidth = 480;
    private const double CropFrameHeight = 270;
    private Border? _coverCropperOverlay;

    private void ShowCoverCropper(string imagePath, Action<BitmapSource> onDone)
    {
        CloseCoverCropper();
        BitmapImage source;
        try
        {
            source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.UriSource = new Uri(imagePath);
            source.EndInit();
            source.Freeze();
        }
        catch (Exception ex)
        {
            ShowNotification("Обложка", $"Не удалось открыть картинку: {ex.Message}", isError: true);
            return;
        }

        double pixelWidth = source.PixelWidth, pixelHeight = source.PixelHeight;
        double baseScale = Math.Max(CropFrameWidth / pixelWidth, CropFrameHeight / pixelHeight);
        double zoom = 1;
        double scale = baseScale;
        double left = (CropFrameWidth - pixelWidth * scale) / 2;
        double top = (CropFrameHeight - pixelHeight * scale) / 2;

        var image = new Image { Source = source, Stretch = Stretch.Fill };
        var canvas = new Canvas { Width = CropFrameWidth, Height = CropFrameHeight, ClipToBounds = true, Background = Brushes.Black, Cursor = Cursors.SizeAll };
        canvas.Children.Add(image);

        void Apply()
        {
            double width = pixelWidth * scale, height = pixelHeight * scale;
            left = Math.Clamp(left, Math.Min(0, CropFrameWidth - width), 0);
            top = Math.Clamp(top, Math.Min(0, CropFrameHeight - height), 0);
            image.Width = width;
            image.Height = height;
            Canvas.SetLeft(image, left);
            Canvas.SetTop(image, top);
        }
        Apply();

        Point? dragStart = null;
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            dragStart = e.GetPosition(canvas);
            canvas.CaptureMouse();
            e.Handled = true;
        };
        canvas.MouseMove += (_, e) =>
        {
            if (dragStart is not { } start) return;
            var now = e.GetPosition(canvas);
            left += now.X - start.X;
            top += now.Y - start.Y;
            dragStart = now;
            Apply();
        };
        canvas.MouseLeftButtonUp += (_, _) =>
        {
            dragStart = null;
            canvas.ReleaseMouseCapture();
        };

        var slider = new Slider { Style = (Style)FindResource("SettingsSlider"), Minimum = 1, Maximum = 4, Value = 1, IsMoveToPointEnabled = true, Width = 260, VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(slider, true);
        void SetZoom(double value)
        {
            double centerX = (CropFrameWidth / 2 - left) / scale;
            double centerY = (CropFrameHeight / 2 - top) / scale;
            zoom = Math.Clamp(value, 1, 4);
            scale = baseScale * zoom;
            left = CropFrameWidth / 2 - centerX * scale;
            top = CropFrameHeight / 2 - centerY * scale;
            Apply();
        }
        slider.ValueChanged += (_, e) => SetZoom(e.NewValue);
        canvas.MouseWheel += (_, e) =>
        {
            slider.Value = Math.Clamp(slider.Value + (e.Delta > 0 ? 0.15 : -0.15), 1, 4);
            e.Handled = true;
        };

        var frame = new Border
        {
            CornerRadius = new CornerRadius(14), BorderBrush = (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, Child = new Border { CornerRadius = new CornerRadius(13), ClipToBounds = true, Child = canvas },
            Margin = new Thickness(0, 16, 0, 0)
        };
        frame.Loaded += (_, _) =>
        {
            if (frame.Child is Border inner)
                inner.Clip = new RectangleGeometry(new Rect(0, 0, CropFrameWidth, CropFrameHeight), 13, 13);
        };

        var zoomRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        zoomRow.Children.Add(FaqIcon("LucideMinus", 16));
        slider.Margin = new Thickness(10, 0, 10, 0);
        zoomRow.Children.Add(slider);
        zoomRow.Children.Add(FaqIcon("LucidePlus", 16));

        var done = new Button { Style = (Style)FindResource("PillButton"), Content = new TextBlock { Text = "Сохранить обложку" }, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Style = (Style)FindResource("OutlinePillButton"), Content = new TextBlock { Text = "Отмена" } };
        WindowChrome.SetIsHitTestVisibleInChrome(done, true);
        WindowChrome.SetIsHitTestVisibleInChrome(cancel, true);
        cancel.Click += (_, _) => CloseCoverCropper();
        done.Click += (_, _) =>
        {
            try
            {
                int x = (int)Math.Round(-left / scale), y = (int)Math.Round(-top / scale);
                int w = (int)Math.Round(CropFrameWidth / scale), h = (int)Math.Round(CropFrameHeight / scale);
                x = Math.Clamp(x, 0, source.PixelWidth - 1);
                y = Math.Clamp(y, 0, source.PixelHeight - 1);
                w = Math.Clamp(w, 1, source.PixelWidth - x);
                h = Math.Clamp(h, 1, source.PixelHeight - y);
                BitmapSource result = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
                double resize = Math.Min(1, 640.0 / w);
                if (resize < 1) result = new TransformedBitmap(result, new ScaleTransform(resize, resize));
                result.Freeze();
                CloseCoverCropper();
                onDone(result);
            }
            catch (Exception ex)
            {
                ShowNotification("Обложка", $"Не удалось обрезать картинку: {ex.Message}", isError: true);
            }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { done, cancel } };

        var title = FaqText("Обложка трека", 16, primary: true);
        title.FontWeight = FontWeights.SemiBold;
        var hint = FaqText("Перетащите картинку и настройте масштаб, в карточке будет видно то, что в рамке", 12.5, primary: false, top: 4);

        var card = new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1E, 0x1E, 0x1E)), BorderBrush = (Brush)FindResource("BrushBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(24, 20, 24, 20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Children = { title, hint, frame, zoomRow, buttons } }
        };
        AddCardGlow(card, TileGlow(Controls.CardGlow.Gray, PanelGlowPeak));
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;

        _coverCropperOverlay = new Border { Background = new SolidColorBrush(ModalShade()), Child = card };
        _coverCropperOverlay.MouseLeftButtonDown += (_, _) => CloseCoverCropper();
        Panel.SetZIndex(_coverCropperOverlay, 120);
        Grid.SetRowSpan(_coverCropperOverlay, 10);
        Grid.SetColumnSpan(_coverCropperOverlay, 10);
        MainGrid.Children.Add(_coverCropperOverlay);
    }

    private void CloseCoverCropper()
    {
        if (_coverCropperOverlay is null) return;
        RemoveLayerAnimated(MainGrid, _coverCropperOverlay);
        _coverCropperOverlay = null;
    }
}
