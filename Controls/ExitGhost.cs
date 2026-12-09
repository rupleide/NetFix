using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Image = System.Windows.Controls.Image;
using Size = System.Windows.Size;
using Point = System.Windows.Point;

namespace NetFix.Controls;

public static class ExitGhost
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(0.14);
    private static readonly DependencyProperty MenuOriginProperty =
        DependencyProperty.RegisterAttached("MenuOrigin", typeof(Point?), typeof(ExitGhost));
    private static bool _menusRegistered;

    public static void RegisterMenus()
    {
        if (_menusRegistered) return;
        _menusRegistered = true;
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnMenuOpened), true);
    }

    private static void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        menu.SetValue(MenuOriginProperty, null);
        var openState = DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu));
        openState.RemoveValueChanged(menu, OnMenuOpenChanged);
        openState.AddValueChanged(menu, OnMenuOpenChanged);
        menu.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RememberOrigin(menu));
    }

    private static void RememberOrigin(ContextMenu menu)
    {
        if (!menu.IsOpen || PresentationSource.FromVisual(menu) is not { CompositionTarget: { } target }) return;
        menu.SetValue(MenuOriginProperty, (Point?)target.TransformFromDevice.Transform(menu.PointToScreen(new Point())));
    }

    private static void OnMenuOpenChanged(object? sender, EventArgs e)
    {
        if (sender is not ContextMenu { IsOpen: false } menu) return;
        DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu)).RemoveValueChanged(menu, OnMenuOpenChanged);
        if (menu.GetValue(MenuOriginProperty) is not Point origin) return;
        var picture = Snapshot(menu);
        if (picture is null) return;
        var image = new Image { Source = picture, Width = menu.ActualWidth, Height = menu.ActualHeight, IsHitTestVisible = false };
        var popup = new Popup
        {
            Child = image,
            AllowsTransparency = true,
            Placement = PlacementMode.AbsolutePoint,
            HorizontalOffset = origin.X,
            VerticalOffset = origin.Y,
            IsHitTestVisible = false,
            StaysOpen = true,
            IsOpen = true
        };
        var fade = FadeOut();
        fade.Completed += (_, _) => popup.IsOpen = false;
        image.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static DoubleAnimation FadeOut() => new(1, 0, Duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };

    private static BitmapSource? Snapshot(FrameworkElement element)
    {
        double width = element.ActualWidth, height = element.ActualHeight;
        if (width < 1 || height < 1) return null;
        var dpi = VisualTreeHelper.GetDpi(element);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var brush = new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(new Size(width, height)) };
            context.DrawRectangle(brush, null, new Rect(new Size(width, height)));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        bitmap.Freeze();
        return bitmap;
    }
}
