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
        settings.SetImportant("WhatsApp", "Family", true);
        settings.Words = "urgent, Ravi";
        using var speaker = new Speaker(silent: true);
        using var reader = new Reader(settings, speaker);
        reader.Add(new Heard(DateTime.Today.AddHours(9), new Announcement("WhatsApp", "Family", "", "Ravi: dinner is ready") { IsChat = true }, null, false));
        reader.Add(new Heard(DateTime.Today.AddHours(10), new Announcement("Gmail", "Your code", "", "482910", Hidden: true), null, false));
        reader.Add(new Heard(DateTime.Today.AddHours(11), new Announcement("Telegram", "Sita", "", string.Join(" ", new string[40]).Replace(" ", "are you coming tomorrow ")) { IsChat = true }, "the laptop was locked", true));
        var window = new MainWindow(settings, speaker, reader) { ShowInTaskbar = false };
        window.Open();
        foreach (var dark in new[] { false, true })
        {
            window.UseTheme(dark);
            window.ShowMain();
            Save(window, dark ? "windows-main-dark" : "windows-main");
            window.ShowPage("Recent");
            Save(window, dark ? "windows-recent-dark" : "windows-recent");
        }
        window.UseTheme(false);
        window.Height = 1000;
        foreach (var page in new[] { "Apps and chats", "What you hear", "Quiet times", "Voice", "Phone and laptop", "Start and updates", "Pause" })
        {
            window.ShowPage(page);
            Save(window, "windows-" + page.Split(' ')[0].ToLowerInvariant());
        }
        settings.Apps.Default = false;
        foreach (var app in new[] { "WhatsApp", "Microsoft Teams", "Outlook" }) { settings.Remember(app, ""); settings.Apps.Set(app, true); }
        window.ShowMain();
        Save(window, "windows-only-main");
        window.ShowPage("Apps and chats");
        Save(window, "windows-only");
        window.ShowPage("What you hear");
        window.Width = window.MinWidth;
        window.Height = 700;
        Save(window, "windows-narrow");
        window.Hide();
        window.Dispatcher.InvokeShutdown();
    }

    static void Save(Window window, string name)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)window.Content;
        Assert.True(root.ActualWidth > 300 && root.ActualHeight > 300);
        var picture = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(root);
        var folder = Directory.CreateDirectory(Environment.GetEnvironmentVariable("SHOTS") ?? Path.Combine(Path.GetTempPath(), "nr-shots"));
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder.FullName, name + ".png"));
        png.Save(file);
    }
}
