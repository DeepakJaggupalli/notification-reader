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

/// <summary>Something that came in.</summary>
public sealed class Heard(DateTime time, Announcement what, string? why, bool missed)
{
    public readonly DateTime Time = time;
    public readonly Announcement What = what;
    /// <summary>Why it was not read aloud, or null when it was.</summary>
    public string? Why = why;
    /// <summary>The user does want to hear this one, but not at that moment.</summary>
    public bool Missed = missed;
}

/// <summary>Looks at the Windows notification centre every two seconds, and at the pop-ups of Teams every second, and reads what is new.</summary>
public sealed class Reader : IDisposable
{
    /// <param name="Title">The chat, the group or, in other apps, the first line.</param>
    /// <param name="Sender">Who wrote it in a group. Empty in a chat of two people.</param>
    sealed record Note(uint Id, string App, string Title, string Sender, string Text, bool IsChat);

    readonly Settings settings;
    readonly Speaker speaker;
    readonly Repeats repeats = new(TimeSpan.FromMinutes(10));
    /// <summary>Windows only reports changes to apps from its store, so this app has to look by itself.</summary>
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) }, teamsTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TeamsPopups teams = new();
    /// <summary>Notifications already dealt with. Null until the first look.</summary>
    HashSet<uint>? known;
    /// <summary>The latest important message of each chat, to be read again if it is still there at that time.</summary>
    readonly Dictionary<(string App, string Chat), (uint Id, DateTime Due, Announcement What)> reminders = new();
    readonly List<Heard> recent = new();
    DateTime caughtUp;
    bool busy, locked, wasPaused;

    /// <summary>Null while Windows lets the app see notifications, otherwise what is wrong.</summary>
    public string? Problem { get; private set; }
    public string Last { get; private set; } = "";
    /// <summary>What came in lately, the newest first. Only kept in memory.</summary>
    public IReadOnlyList<Heard> Recent => recent;
    /// <summary>What the user can still catch up on, the oldest first.</summary>
    public List<Heard> Missed => recent.Where(h => h.Missed).Reverse().ToList();
    /// <summary>Reading goes on by itself at this time.</summary>
    public DateTime PausedUntil { get; private set; }
    public bool Paused => DateTime.Now < PausedUntil;
    /// <summary>When an important message is read once more.</summary>
    public TimeSpan RemindAfter { get; set; } = TimeSpan.FromMinutes(5);
    public event Action? Changed;

    public Reader(Settings settings, Speaker speaker)
    {
        this.settings = settings;
        this.speaker = speaker;
        SystemEvents.SessionSwitch += OnSession;
        timer.Tick += async (_, _) => await Look();
        teamsTimer.Tick += async (_, _) => await LookAtTeams();
    }

    public void Start() { timer.Start(); teamsTimer.Start(); _ = Look(); }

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
            if (wasPaused != Paused) { wasPaused = Paused; Changed?.Invoke(); }
            Remind();
            CatchUp();
            foreach (var n in fresh) if (Parse(n) is { } note) Arrived(note);
        }
        catch (Exception e) { SetProblem("Windows did not hand over the notifications. Trying again."); Log.Write("ERROR " + e.Message); }
        finally { busy = false; }
    }

    async Task LookAtTeams()
    {
        if (!settings.Apps.IsOn(TeamsPopups.App)) return;
        try { foreach (var (title, text, isGroup) in await teams.Look()) Arrived(Message(0, TeamsPopups.App, title, text, isGroup)); }
        catch (Exception e) { Log.Write("ERROR " + e.Message); }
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
        var appOn = settings.Apps.IsOn(note.App);
        var unwanted = !appOn ? "this app is switched off"
            : settings.LeaveChats && note.IsChat ? "chat apps are left to your phone"
            : Unwanted(note);
        var important = settings.IsImportant(note.App, note.Title) || HasMyWord(note);
        var why = unwanted ?? NotNow(important);
        var what = Announce(note) with { Important = important };
        if (appOn) Add(new Heard(DateTime.Now, what, why, why != null && unwanted == null));
        Last = $"{note.App}, {DateTime.Now:t}: " + (why == null ? "read aloud" : "not read, because " + why);
        if (why == null) speaker.Say(what, settings); else Log.Write($"SKIP {note.App}: {why}");
        if (important && unwanted == null && settings.Remind) reminders[(note.App, note.Title)] = (note.Id, DateTime.Now + RemindAfter, what);
        if (remembered) settings.Save();
        Changed?.Invoke();
    }

    internal void Add(Heard h)
    {
        recent.Insert(0, h);
        if (recent.Count > 50) recent.RemoveAt(50);
    }

    // ---- what the user asks for

    /// <summary>Reads what is in the notification centre now. Only the app and chat choices apply.</summary>
    public async Task<int?> ReadDrawer()
    {
        IReadOnlyList<UserNotification>? all;
        try { all = await Drawer(); }
        catch (Exception e) { Log.Write("ERROR " + e.Message); return null; }
        speaker.Stop();
        if (all == null) return null;
        var said = new HashSet<Announcement>();
        foreach (var n in all.OrderBy(n => n.CreationTime))
        {
            if (Parse(n) is not { } note || !settings.Apps.IsOn(note.App) || Unwanted(note) != null) continue;
            var what = Announce(note);
            if (said.Add(what) || note.IsChat) Again(what);
        }
        known?.UnionWith(all.Select(n => n.Id));
        Log.Write($"DRAWER {said.Count}");
        Changed?.Invoke();
        return said.Count;
    }

    public void ReadMissed()
    {
        speaker.Stop();
        foreach (var h in Missed) Again(h.What);
        Changed?.Invoke();
    }

    public void ReadAgain(Announcement what)
    {
        speaker.Stop();
        Again(what);
        Changed?.Invoke();
    }

    void Again(Announcement what)
    {
        NotMissed(what);
        speaker.Say(what with { Asked = true }, settings);
    }

    void NotMissed(Announcement what)
    {
        foreach (var h in recent.Where(h => h.Missed && (h.What.App, h.What.Chat, h.What.Text) == (what.App, what.Chat, what.Text)))
            (h.Missed, h.Why) = (false, null);
    }

    public void Forget()
    {
        recent.Clear();
        Changed?.Invoke();
    }

    public void Pause(DateTime until)
    {
        PausedUntil = until;
        if (Paused) speaker.Stop();
        Changed?.Invoke();
    }

    // ---- reading later

    /// <summary>Reads important messages once more that are still in the notification centre after a while.</summary>
    void Remind()
    {
        foreach (var (key, r) in reminders.Where(r => r.Value.Due <= DateTime.Now).Select(r => (r.Key, r.Value)).ToList())
        {
            var there = known!.Contains(r.Id);
            if (there && NotNow(important: true) != null) continue; // later, when it may speak again
            reminders.Remove(key);
            if (!there) continue;
            NotMissed(r.What);
            speaker.Say(r.What with { App = "Reminder, " + r.What.App }, settings);
        }
    }

    /// <summary>When the quiet time is over, tells what was missed: a few messages in full, or how many there are.</summary>
    void CatchUp()
    {
        if (!settings.CatchUp) return;
        var missed = Missed.Where(h => h.Time > caughtUp).ToList();
        if (missed.Count == 0 || NotNow() != null) return;
        caughtUp = DateTime.Now;
        Log.Write($"CATCH UP {missed.Count}");
        if (missed.Count <= 5) foreach (var h in missed) Again(h.What);
        else speaker.Say(new Announcement("Notification Reader", "", "", Logic.Missed(missed.Select(h => h.What.App).ToList())) { Asked = true }, settings);
        Changed?.Invoke();
    }

    // ---- understanding a notification

    Announcement Announce(Note note) => new(
        note.App, note.Title, note.Sender, note.Text, settings.NameOnly,
        settings.Otp && Logic.HidesCode(note.Title, note.Text, note.IsChat)) { IsChat = note.IsChat };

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
        var title = texts.Count > 1 ? texts[0] : "";
        var text = string.Join(". ", texts.Skip(texts.Count > 1 ? 1 : 0));
        return Logic.IsChatApp(app) ? Message(n.Id, app, title, text)
            : new Note(n.Id, app, Logic.ChatName(Logic.Plain(title)), "", Logic.Plain(text), IsChat: false);
    }

    static Note Message(uint id, string app, string title, string text, bool isGroup = false)
    {
        var (sender, message) = Logic.FromGroup(text, isGroup);
        return new Note(id, app, Logic.ChatName(Logic.Plain(title)), sender, message, IsChat: true);
    }

    // ---- why something is not read, in words for the window

    static string About(Note note) => note.IsChat ? $"{note.Sender} {note.Text}" : $"{note.Title} {note.Text}";
    bool HasMyWord(Note note) => Logic.HasWord(About(note), Logic.Words(settings.Words));

    /// <summary>The user does not want to hear this one, now or later.</summary>
    string? Unwanted(Note note) =>
        HasMyWord(note) ? null
        : !settings.ChatOn(note.App, note.Title) && !settings.IsTyped(note.App, note.Sender) ? "this chat is switched off"
        : settings.SkipGroups && note.Sender.Length > 0 && !settings.IsChosen(note.App, note.Title) ? "group chats are skipped"
        : Logic.HasWord(About(note), Logic.Words(settings.Skip)) ? "it has a word you skip"
        : null;

    /// <summary>This is not the moment to speak. Important messages do not wait for the last three.</summary>
    string? NotNow(bool important = false)
    {
        if (!settings.Enabled) return "reading is switched off";
        if (Paused) return "you paused it";
        if (settings.QuietLocked && locked) return "the laptop was locked";
        if (settings.QuietMic && Device.MicrophoneInUse()) return "the microphone was in use";
        if (settings.Headphones && !Device.HasHeadphones()) return "no headphones were connected";
        if (important) return null;
        if (settings.QuietDnd && Device.DoNotDisturb()) return "Do not disturb was on";
        if (settings.QuietUsing && Device.InUse()) return "you were using the laptop";
        var now = DateTime.Now.TimeOfDay;
        if (settings.Quiet && Logic.InQuietHours((int)now.TotalMinutes, settings.QuietStart, settings.QuietEnd)) return "it was quiet hours";
        return null;
    }

    public void Dispose() { timer.Stop(); teamsTimer.Stop(); SystemEvents.SessionSwitch -= OnSession; }
}
