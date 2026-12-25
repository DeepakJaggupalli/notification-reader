using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NotificationReader;
using Xunit;

/// <summary>Opens the real window with made-up data and keeps pictures of it in the shots folder.</summary>
public class WindowTests
{
    [Fact]
    public void WindowOpensInLightAndDark()
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { Draw(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    static void Draw()
    {
        var settings = new Settings();
        settings.Remember("WhatsApp", "Family"); settings.Remember("WhatsApp", "Office"); settings.Remember("WhatsApp", "Ravi");
        settings.Remember("OneDrive", "Files are synced"); settings.Remember("Gmail", "");
        settings.ChatRule("WhatsApp").Set("Office", false);
        settings.Apps.Set("OneDrive", false);
        using var speaker = new Speaker(silent: true);
        using var reader = new Reader(settings, speaker);
        var window = new MainWindow(settings, speaker, reader) { ShowInTaskbar = false, Height = 1600 };
        window.Open();
        foreach (var dark in new[] { false, true })
        {
            window.UseTheme(dark);
            Save(window, dark ? "windows-main-dark" : "windows-main");
        }
        window.UseTheme(false);
        window.ShowChoices();
        Save(window, "windows-choices");
        window.Hide();
    }

    static void Save(Window window, string name)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)window.Content;
        Assert.True(root.ActualWidth > 300 && root.ActualHeight > 300);
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            d.DrawRectangle(window.Background, null, area);
            d.DrawRectangle(new VisualBrush(root), null, area);
        }
        var picture = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        var folder = Directory.CreateDirectory(Environment.GetEnvironmentVariable("SHOTS") ?? Path.Combine(Path.GetTempPath(), "nr-shots"));
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder.FullName, name + ".png"));
        png.Save(file);
    }
}
