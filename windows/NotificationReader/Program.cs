using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace NotificationReader;

/// <summary>
/// Starts the app, keeps one copy running and shows the icon near the clock.
/// --tray starts without a window. For testing: --log FILE writes what happens and reminds after 15 seconds
/// instead of 5 minutes, --silent plays no sound.
/// </summary>
public static class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "NotificationReader";

    [STAThread]
    public static void Main(string[] args)
    {
        var log = Array.IndexOf(args, "--log");
        if (log >= 0 && log + 1 < args.Length) Log.To(Path.GetFullPath(args[log + 1]));

        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "NotificationReader.Show", out var first);
        // A test leaves the user's own copy alone.
        if (!Log.IsOn && Update.OlderCopy() is { } old && Update.IsWanted(old))
        {
            show.Dispose(); // or the copy that starts now would take this one for a running reader
            Update.Replace(old, args);
            return;
        }
        // Already running: show that window instead of starting a second reader. The user opened this one, so only this one can let it come to the front.
        if (!first) { AllowSetForegroundWindow(-1); show.Set(); return; }

        Log.Write("START " + Environment.OSVersion.Version);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            // Keep reading notifications, but do not hide that something went wrong.
            Log.Write("CRASH " + e.Exception);
            e.Handled = true;
            MessageBox.Show("Something went wrong: " + e.Exception.Message, "Notification Reader");
        };

        // The graphics driver would double the memory of the app, and a window this simple does not need it.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        Settings settings;
        try { settings = Settings.Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("The file with your choices cannot be opened. Close the program that uses it, and start this app again.\n\n" + e.Message, "Notification Reader");
            return;
        }
        // The folder was moved: Windows would not find the app any more.
        if (!Log.IsOn && StartsFrom is { } from && !File.Exists(from)) StartsWithWindows = true;
        using var speaker = new Speaker(args.Contains("--silent"));
        using var reader = new Reader(settings, speaker);
        if (Log.IsOn) reader.RemindAfter = TimeSpan.FromSeconds(15);
        var window = new MainWindow(settings, speaker, reader);
        using var tray = new Tray(settings, speaker, reader, window, app);
        using var keys = new HotKeys(settings, speaker, reader);

        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.Dispatcher.BeginInvoke(new Action(window.Open)), null, -1, false);
        reader.Start();
        if (!args.Contains("--tray")) window.Open();
        // Not app.Run(): that ends the app as soon as Windows asks whether it may shut down, also when the user then cancels it.
        Dispatcher.Run();
    }

    /// <summary>The copy that starts with Windows, if any.</summary>
    public static string? StartsFrom
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return (k?.GetValue(RunName) as string)?.Split('"') is { Length: > 1 } parts ? parts[1] : null;
        }
    }

    public static bool StartsWithWindows
    {
        get => Exe.Equals(StartsFrom, StringComparison.OrdinalIgnoreCase);
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Exe}\" --tray"); else k.DeleteValue(RunName, false);
        }
    }

    public static string Exe => System.Reflection.Assembly.GetExecutingAssembly().Location;

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
}

/// <summary>The icon near the clock and its menu.</summary>
sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon icon;

    public Tray(Settings settings, Speaker speaker, Reader reader, MainWindow window, Application app)
    {
        var menu = new Forms.ContextMenuStrip();
        var enabled = new Forms.ToolStripMenuItem("Read notifications aloud", null, (_, _) => window.SetEnabled(!settings.Enabled));
        var pause = new Forms.ToolStripMenuItem("", null, (_, _) => reader.Pause(reader.Paused ? DateTime.MinValue : DateTime.Now.AddHours(1)));
        menu.Items.Add("Open", null, (_, _) => window.Open());
        menu.Items.Add(enabled);
        menu.Items.Add(pause);
        menu.Items.Add("Read my notifications now", null, async (_, _) => await reader.ReadDrawer());
        menu.Items.Add("Say the last one again", null, (_, _) => reader.ReadLast());
        menu.Items.Add("Stop talking", null, (_, _) => reader.Stop());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => { speaker.Stop(); app.Dispatcher.InvokeShutdown(); });
        menu.Opening += (_, _) =>
        {
            enabled.Checked = settings.Enabled;
            pause.Text = reader.Paused ? $"Go on reading (paused until {reader.PausedUntil:t})" : "Pause for 1 hour";
        };

        using var image = Application.GetResourceStream(new Uri("pack://application:,,,/NotificationReader;component/app.ico")).Stream;
        icon = new Forms.NotifyIcon { Icon = new Icon(image, Forms.SystemInformation.SmallIconSize), Text = "Notification Reader", ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) window.Open(); };
        window.Hidden += () =>
        {
            if (settings.TrayHintShown) return;
            settings.TrayHintShown = true;
            settings.Save();
            icon.ShowBalloonTip(5000, "Notification Reader is still running", "Find it near the clock. Right-click it to exit.", Forms.ToolTipIcon.None);
        };
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
