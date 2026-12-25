using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NotificationReader;
using Xunit;

/// <summary>Opens the real window with made-up data and keeps pictures of it in the shots folder.</summary>
[Collection("One voice at a time")]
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
        reader.Add(new Heard(DateTime.Today.AddHours(10), new Announcement("Phone Link", "Your code is 482910", "", "Tap to copy", Hidden: true) { IsChat = true }, null, false));
        reader.Add(new Heard(DateTime.Today.AddHours(11), new Announcement("Telegram", "Sita", "", string.Join(" ", new string[40]).Replace(" ", "are you coming tomorrow ")) { IsChat = true }, "the laptop was locked", true));
        var window = new MainWindow(settings, speaker, reader) { ShowInTaskbar = false };
        window.FindApps = () => Task.FromResult((
            new Dictionary<string, bool> { ["WhatsApp"] = true, ["Telegram"] = true, ["Calculator"] = false, ["Spotify"] = false, ["Notepad"] = false },
            new List<string> { "WhatsApp Business", "Swiggy", "Telegram" }));
        window.Open();
        foreach (var dark in new[] { false, true })
        {
            window.UseTheme(dark);
            window.ShowMain();
            Save(window, dark ? "windows-main-dark" : "windows-main");
            window.ShowPage("Recent");
            Save(window, dark ? "windows-recent-dark" : "windows-recent");
        }
        Choose(window, "Choices for Telegram Sita", "Read Sita", "windows-recent-menu");
        Assert.False(settings.ChatOn("Telegram", "Sita"));
        Assert.Empty(reader.Missed); // the user does not want to hear Sita any more
        Choose(window, "Choices for Telegram Sita", "Important, also in quiet times");
        Assert.True(settings.IsImportant("Telegram", "Sita") && settings.ChatOn("Telegram", "Sita"));
        Choose(window, "Choices for Gmail Your code", "Read Gmail");
        Assert.False(settings.Apps.IsOn("Gmail"));
        settings.Apps.Set("Gmail", true);
        Choose(window, "Choices for Phone Link", "Read Phone Link");
        Assert.Single(window.Choices!.Items); // the first line holds a code, so there is no choice for it that would keep it
        settings.Apps.Set("Phone Link", true);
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
        Assert.True(settings.Seen.ContainsKey("Telegram")); // it sent something before, says Windows
        Save(window, "windows-only");
        settings.ChatRule("WhatsApp").Default = false;
        settings.Typed["WhatsApp"] = "Family, Project team";
        Find<TextBox>(window, "Find an app").Text = "what";
        Click(window, "Choose chats in WhatsApp");
        Save(window, "windows-only-chats");
        Find<TextBox>(window, "Find an app").Text = "";
        Save(window, "windows-only-more");
        Click(window, "Show 2 apps on your phone"); // Telegram is on both, and it is among the user's apps already
        Find<CheckBox>(window, "WhatsApp Business").IsChecked = true;
        Assert.True(settings.Apps.IsOn("WhatsApp Business"));
        Find<CheckBox>(window, "Swiggy").BringIntoView();
        Save(window, "windows-only-phone");
        Click(window, "Show 3 more apps");
        Find<CheckBox>(window, "Spotify").IsChecked = true;
        Assert.True(settings.Apps.IsOn("Spotify"));
        Find<CheckBox>(window, "Spotify").BringIntoView();
        Save(window, "windows-only-all");
        window.ShowPage("What you hear");
        window.Width = window.MinWidth;
        window.Height = 700;
        Save(window, "windows-narrow");
        window.Hide();
        window.Dispatcher.InvokeShutdown();
    }

    /// <summary>Opens the menu of a message under Recent and clicks one line of it.</summary>
    static void Choose(Window window, string button, string line, string? picture = null)
    {
        Click(window, button);
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var menu = ((MainWindow)window).Choices!;
        Assert.True(menu.IsOpen);
        if (picture != null) Save(menu, picture);
        var item = menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetName(i) == line);
        item.IsChecked = !item.IsChecked;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
    }

    static void Click(Window window, string name) => Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    static T Find<T>(Window window, string name) where T : FrameworkElement
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        T? In(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if ((child is T found && AutomationProperties.GetName(found) == name ? found : In(child)) is { } hit) return hit;
            }
            return null;
        }
        return In(window) ?? throw new Exception("not in the window: " + name);
    }

    static void Save(Window window, string name)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)window.Content;
        Assert.True(root.ActualWidth > 300 && root.ActualHeight > 300);
        Save(root, name);
    }

    static void Save(FrameworkElement root, string name)
    {
        var picture = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(root);
        var folder = Directory.CreateDirectory(Environment.GetEnvironmentVariable("SHOTS") ?? Path.Combine(Path.GetTempPath(), "nr-shots"));
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder.FullName, name + ".png"));
        png.Save(file);
    }
}
