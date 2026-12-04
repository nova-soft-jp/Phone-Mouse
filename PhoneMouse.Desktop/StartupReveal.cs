using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhoneMouse.Desktop;

public sealed class StartupReveal : System.Windows.Controls.Control
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(StartupReveal),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SwingAngleProperty = DependencyProperty.Register(
        "SwingAngle", typeof(double), typeof(StartupReveal),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public BitmapSource? Logo { get; set; }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Logo is null || ActualWidth <= 0 || ActualHeight <= 0) return;

        // Coordinates of the transparent phone screen in the existing app icon.
        const double screenCenter = 0.512;
        const double screenWidth = 0.26;
        const double screenHeight = 0.46;
        const double initialSize = 112;
        var bounds = new Rect(RenderSize);
        var center = new System.Windows.Point(bounds.Width / 2, bounds.Height / 2);
        var progress = (double)GetValue(ProgressProperty);
        var finalSize = Math.Max(bounds.Width / screenWidth, bounds.Height / screenHeight) * 1.25;
        var size = progress < 0
            ? initialSize * (1 + 0.14 * progress)
            : initialSize * Math.Pow(finalSize / initialSize, progress);
        var logoBounds = new Rect(center.X - size * screenCenter, center.Y - size * screenCenter, size, size);

        drawing.PushClip(new RectangleGeometry(bounds));
        if (progress <= 0)
        {
            drawing.DrawRectangle(Background, null, bounds);
        }
        else
        {
            var opening = new Rect(center.X - size * screenWidth / 2, center.Y - size * screenHeight / 2,
                size * screenWidth, size * screenHeight);
            var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
            mask.Children.Add(new RectangleGeometry(bounds));
            mask.Children.Add(new RectangleGeometry(opening, size * 0.018, size * 0.018));
            drawing.DrawGeometry(Background, null, mask);
        }
        var angle = (double)GetValue(SwingAngleProperty);
        drawing.PushTransform(new RotateTransform(angle, center.X, center.Y + initialSize * 0.65));
        drawing.DrawImage(Logo, logoBounds);
        drawing.Pop();
        drawing.Pop();
    }
}
