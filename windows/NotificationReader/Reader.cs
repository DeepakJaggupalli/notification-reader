using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NotificationReader;

/// <summary>Looks at the Windows notification centre every two seconds and reads what is new.</summary>
public sealed class Reader : IDisposable
{
    sealed record Note(string App, string Title, string Text, bool IsChat);

    readonly Settings settings;
    readonly Speaker speaker;
    readonly Repeats repeats = new(TimeSpan.FromMinutes(10));
    /// <summary>Windows only reports changes to apps from its store, so this app has to look by itself.</summary>
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    /// <summary>Notifications already dealt with. Null until the first look.</summary>
    HashSet<uint>? known;
    bool busy, locked;

    /// <summary>Null while Windows lets the app see notifications, otherwise what is wrong.</summary>
    public string? Problem { get; private set; }
    public string Last { get; private set; } = "";
    public event Action? Changed;

    public Reader(Settings settings, Speaker speaker)
    {
        this.settings = settings;
        this.speaker = speaker;
        SystemEvents.SessionSwitch += OnSession;
        timer.Tick += async (_, _) => await Look();
    }

    public void Start() { timer.Start(); _ = Look(); }

    void OnSession(object sender, SessionSwitchEventArgs e)
    {
        Log.Write("SESSION " + e.Reason);
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            locked = true;
            if (settings.QuietLocked) speaker.Stop();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock) locked = false;
    }

    async Task Look()
    {
        if (busy) return;
        busy = true;
        try
        {
            var all = await Drawer();
            if (all == null) return;
            // Whatever is there at the start is not new.
            var fresh = known == null ? new() : all.Where(n => !known.Contains(n.Id)).OrderBy(n => n.CreationTime).ToList();
            if (known == null)
            {
                Log.Write($"READY {all.Count} already there");
                var remembered = false;
                foreach (var n in all) if (Parse(n) is { } note) remembered |= Remember(note);
                if (remembered) { settings.Save(); Changed?.Invoke(); }
            }
            known = new(all.Select(n => n.Id));
            foreach (var n in fresh) if (Parse(n) is { } note) Arrived(note);
        }
        catch (Exception e) { SetProblem("Windows did not hand over the notifications. Trying again."); Log.Write("ERROR " + e.Message); }
        finally { busy = false; }
    }

    async Task<IReadOnlyList<UserNotification>?> Drawer()
    {
        var listener = UserNotificationListener.Current;
        var access = listener.GetAccessStatus();
        if (access == UserNotificationListenerAccessStatus.Unspecified) access = await listener.RequestAccessAsync();
        if (access != UserNotificationListenerAccessStatus.Allowed)
        {
            SetProblem("Windows is not letting apps see your notifications. Open the settings and allow notification access.");
            return null;
        }
        var all = await listener.GetNotificationsAsync(NotificationKinds.Toast);
        SetProblem(null);
        return all;
    }

    void SetProblem(string? p)
    {
        if (p == Problem) return;
        Problem = p;
        if (p != null) Log.Write("PROBLEM " + p);
        Changed?.Invoke();
    }

    void Arrived(Note note)
    {
        var remembered = Remember(note);
        if (!note.IsChat && repeats.Seen($"{note.App}|{note.Title}|{note.Text}", DateTime.UtcNow))
        {
            Log.Write($"SKIP {note.App}: repeat");
            if (remembered) settings.Save();
            return;
        }
        var why = QuietReason(note);
        Last = $"{note.App}, {DateTime.Now:t}: " + (why == null ? "read aloud" : "not read, because " + why);
        if (why == null) Say(note); else Log.Write($"SKIP {note.App}: {why}");
        if (remembered) settings.Save();
        Changed?.Invoke();
    }

    /// <summary>Reads what is in the notification centre now. The user asked, so only their app and chat choices apply.</summary>
    public async Task<int?> ReadDrawer()
    {
        speaker.Stop();
        IReadOnlyList<UserNotification>? all;
        try { all = await Drawer(); }
        catch (Exception e) { Log.Write("ERROR " + e.Message); return null; }
        if (all == null) return null;
        var said = new HashSet<Note>();
        foreach (var n in all.OrderBy(n => n.CreationTime))
        {
            if (Parse(n) is not { } note || !settings.Apps.IsOn(note.App) || !settings.ChatOn(note.App, note.Title)) continue;
            if (said.Add(note) || note.IsChat) Say(note);
        }
        known?.UnionWith(all.Select(n => n.Id));
        Log.Write($"DRAWER {said.Count}");
        return said.Count;
    }

    void Say(Note note) => speaker.Say(new Announcement(
        note.App, note.Title, "", note.Text, settings.NameOnly,
        settings.Otp && Logic.HidesCode(note.Title, note.Text, note.IsChat)), settings);

    bool Remember(Note note) =>
        settings.Remember(note.App, Logic.HidesCode(note.Title, "", note.IsChat) || !settings.Apps.IsOn(note.App) ? "" : note.Title);

    static Note? Parse(UserNotification n)
    {
        try { return Describe(n); }
        catch (Exception e) { Log.Write("SKIP unreadable: " + e.Message); return null; }
    }

    static Note? Describe(UserNotification n)
    {
        string app = "", id = "";
        // Windows cannot name some older desktop programs.
        try { app = n.AppInfo.DisplayInfo.DisplayName ?? ""; id = n.AppInfo.AppUserModelId ?? ""; }
        catch (Exception e) when (e is COMException or NullReferenceException or ArgumentException) { }
        if (id.Contains("NotificationReader") || app == "Notification Reader") return null;

        var texts = n.Notification.Visual.Bindings
            .Select(b => b.GetTextElements().Select(t => (t.Text ?? "").Trim()).Where(t => t.Length > 0).ToList())
            .FirstOrDefault(t => t.Count > 0);
        if (texts == null) return null;
        (app, texts) = Logic.Origin(app.Trim(), texts);
        var title = texts.Count > 1 ? Logic.ChatName(texts[0]) : "";
        return new Note(app, title, string.Join(". ", texts.Skip(texts.Count > 1 ? 1 : 0)), Logic.IsChatApp(app));
    }

    /// <summary>Why this may not be read aloud now, in words for the main window. Null means it may.</summary>
    string? QuietReason(Note note)
    {
        if (!settings.Enabled) return "reading is switched off";
        if (!settings.Apps.IsOn(note.App)) return "this app is switched off";
        if (!settings.ChatOn(note.App, note.Title)) return "this chat is switched off";
        if (settings.LeaveChats && note.IsChat) return "chat apps are left to your phone";
        if (settings.QuietDnd && Device.DoNotDisturb()) return "Do not disturb was on";
        if (settings.QuietLocked && locked) return "the laptop was locked";
        if (settings.QuietMic && Device.MicrophoneInUse()) return "the microphone was in use";
        if (settings.Headphones && !Device.HasHeadphones()) return "no headphones were connected";
        var now = DateTime.Now.TimeOfDay;
        if (settings.Quiet && Logic.InQuietHours((int)now.TotalMinutes, settings.QuietStart, settings.QuietEnd)) return "it was quiet hours";
        return null;
    }

    public void Dispose() { timer.Stop(); SystemEvents.SessionSwitch -= OnSession; }
}
