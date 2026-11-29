using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace PhoneMouse.Desktop;

internal sealed class CursorMarker : Window
{
    private const int MarkerSize = 112;
    private const int ExtendedStyle = -20;
    private const int ClickThrough = 0x00000020;
    private const uint NoActivate = 0x0010;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(1200) };

    public CursorMarker()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Width = Height = MarkerSize;
        IsHitTestVisible = false;
        Content = new Grid
        {
            Children =
            {
                new Ellipse { Margin = new Thickness(10), Stroke = Brushes.Black, StrokeThickness = 8 },
                new Ellipse
                {
                    Margin = new Thickness(10),
                    Stroke = new SolidColorBrush(Color.FromRgb(255, 224, 75)),
                    StrokeThickness = 4
                }
            }
        };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLongW(handle, ExtendedStyle, GetWindowLongW(handle, ExtendedStyle) | ClickThrough);
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Hide();
        };
        Closed += (_, _) => timer.Stop();
    }

    public void ShowAtCursor()
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        Show();
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowPos(handle, (nint)(-1), cursor.X - MarkerSize / 2, cursor.Y - MarkerSize / 2,
            MarkerSize, MarkerSize, NoActivate);
        timer.Stop();
        timer.Start();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowLongW(nint window, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
