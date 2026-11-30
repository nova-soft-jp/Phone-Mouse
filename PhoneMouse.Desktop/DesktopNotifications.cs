using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Xml.Linq;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace PhoneMouse.Desktop;

internal sealed class DesktopNotifications
{
    private const string AppId = "NovaSoft.PhoneMouse.Notifications";
    private const string AppName = "Phone-Mouse";
    private (ToastNotifier Notifier, string IconUri)? registration;

    public void Show(string title, string message)
    {
        try
        {
            var (notifier, iconUri) = registration ??= Register();
            var content = new XElement("toast",
                new XElement("visual",
                    new XElement("binding", new XAttribute("template", "ToastGeneric"),
                        new XElement("image", new XAttribute("placement", "appLogoOverride"), new XAttribute("src", iconUri)),
                        new XElement("text", title),
                        new XElement("text", message))));
            var xml = new XmlDocument();
            xml.LoadXml(content.ToString(SaveOptions.DisableFormatting));
            notifier.Show(new ToastNotification(xml));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or COMException)
        {
            Trace.TraceWarning("Phone-Mouse could not show a Windows notification: {0}", ex);
        }
    }

    private static (ToastNotifier Notifier, string IconUri) Register()
    {
        var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PhoneMouse;component/assets/phone_mouse.ico"))
            ?? throw new FileNotFoundException("Phone-Mouse の通知アイコンを読み込めません。");
        using var source = resource.Stream;
        using var icon = new Icon(source, 48, 48);
        using var bitmap = icon.ToBitmap();
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);

        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneMouse");
        string iconPath = Path.Combine(directory, "notification-icon.png");
        Directory.CreateDirectory(directory);
        byte[] iconBytes = png.ToArray();
        if (!File.Exists(iconPath) || !iconBytes.AsSpan().SequenceEqual(File.ReadAllBytes(iconPath)))
            File.WriteAllBytes(iconPath, iconBytes);

        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId);
        key.SetValue("DisplayName", AppName);
        key.SetValue("IconUri", iconPath);
        return (ToastNotificationManager.CreateToastNotifier(AppId), new Uri(iconPath).AbsoluteUri);
    }
}
