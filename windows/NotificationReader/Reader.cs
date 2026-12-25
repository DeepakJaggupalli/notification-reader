using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NotificationReader;

/// <summary>Something that came in.</summary>
public sealed class Heard(DateTime time, Announcement what, string? why, bool missed, bool fromPhone = false)
{
    public readonly DateTime Time = time;
    public readonly Announcement What = what;
    /// <summary>Phone Link brought it from the phone.</summary>
    public readonly bool FromPhone = fromPhone;
    /// <summary>The same message also came the other way, from the phone or from an app on the laptop.</summary>
    public bool CameTwice;
    /// <summary>Why it was not read aloud, or null when it was.</summary>
    public string? Why = why;
    /// <summary>The user does want to hear this one, but not at that moment.</summary>
    public bool Missed = missed;
    /// <summary>The user knows how many were missed, and this one was counted.</summary>
    public bool Told;
}

/// <summary>Looks at the Windows notification centre as soon as something changes there, and at the pop-ups of Teams every second, and reads what is new.</summary>
public sealed class Reader : IDisposable
{
    /// <param name="Title">The chat, the group or, in other apps, the first line.</param>
    /// <param name="Sender">Who wrote it in a group. Empty in a chat of two people.</param>
    /// <param name="FromPhone">Phone Link brought it from an app on the phone.</param>
    internal sealed record Note(uint Id, string App, string Title, string Sender, string Text, bool IsChat, bool FromPhone = false);

    const string Me = "Notification Reader";

    readonly Settings settings;
    readonly Speaker speaker;
    readonly Repeats repeats = new(TimeSpan.FromMinutes(10));
    /// <summary>
    /// Phone Link can show the same one a second time after a moment. Later it is a new one: when a company hides the text, every mail says "You have a new message".
    /// </summary>
    internal Repeats PhoneRepeats = new(TimeSpan.FromSeconds(10));
    /// <summary>
    /// Windows only reports changes to apps from its store, so this app has to look by itself. In between it watches for a sign of a change:
    /// WhatsApp keeps only the newest message of a chat, so the one before it can be gone a second later.
    /// </summary>
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) }, signTimer = new() { Interval = TimeSpan.FromMilliseconds(100) },
        teamsTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TeamsPopups teams = new();
    /// <summary>Notifications already dealt with. Null until the first look.</summary>
    HashSet<uint>? known;
    /// <summary>The latest important message of each chat, to be read again if it is still there at that time.</summary>
    readonly Dictionary<(string App, string Chat), (uint Id, DateTime Due, Announcement What)> reminders = new();
    readonly List<Heard> recent = new();
    /// <summary>The reasons to be quiet that were there at the last look, or when the user asked for something.</summary>
    List<string> quiet = new();
    DateTime changed;
    readonly Stopwatch sinceLook = Stopwatch.StartNew();
    bool busy, locked, wasPaused;

    /// <summary>Null while Windows lets the app see notifications, otherwise what is wrong.</summary>
    public string? Problem { get; private set; }
    public string Last { get; private set; } = "";
    /// <summary>What came in lately, the newest first. Only kept in memory.</summary>
    public IReadOnlyList<Heard> Recent => recent;
    /// <summary>What the user can still catch up on, the oldest first.</summary>
    public List<Heard> Missed => recent.Where(h => h.Missed && Unwanted(h.What) == null).Reverse().ToList();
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
        // After an update, Windows signs in by itself and locks the screen again before this app starts.
        locked = Device.Locked();
        if (locked) Log.Write("LOCKED");
        timer.Tick += async (_, _) => await Look();
        // Some apps change a notification many times a second, for example to show how far a download is.
        signTimer.Tick += async (_, _) => { if (!busy && sinceLook.ElapsedMilliseconds >= 300 && Device.NotificationsChanged() != changed) await Look(); };
        teamsTimer.Tick += async (_, _) => await LookAtTeams();
    }

    public void Start()
    {
        timer.Start(); signTimer.Start(); teamsTimer.Start();
        if (PhoneApps.Last() != null) _ = InstalledApps.Find(); // an app that is on both has one switch
        _ = Look();
    }

    void OnSession(object sender, SessionSwitchEventArgs e)
    {
        Log.Write("SESSION " + e.Reason);
        if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock) locked = false;
        Quieten();
    }

    async Task Look()
    {
        if (busy) return;
        busy = true;
        sinceLook.Restart();
        changed = Device.NotificationsChanged();
        try
        {
            Quieten();
            var all = await Drawer();
            // Whatever is there at the start is not new.
            var fresh = all == null || known == null ? new() : all.Where(n => !known.Contains(n.Id)).OrderBy(n => n.CreationTime).ToList();
            if (all != null && known == null)
            {
                Log.Write($"READY {all.Count} already there");
                var remembered = false;
                foreach (var note in await Parse(all)) remembered |= Remember(note);
                if (remembered) { settings.Save(); Changed?.Invoke(); }
            }
            if (all != null) known = new(all.Select(n => n.Id));
            var notes = await Parse(fresh);
            if (wasPaused != Paused) { wasPaused = Paused; Changed?.Invoke(); }
            Remind(notes);
            CatchUp();
            foreach (var note in notes) Arrived(note);
        }
        catch (Exception e) { SetProblem("Windows did not hand over the notifications. Trying again."); Log.Write("ERROR " + e.Message); }
        finally { busy = false; }
    }

    async Task LookAtTeams()
    {
        if (!settings.Apps.IsOn(TeamsPopups.App)) return;
        // Teams leaves nothing in the notification centre, so its messages count as seen when the user opens it.
        if (reminders.Count > 0 && TeamsPopups.InFront())
            foreach (var key in reminders.Keys.Where(k => k.App == TeamsPopups.App).ToList()) reminders.Remove(key);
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

    internal void Arrived(Note note)
    {
        var remembered = Remember(note);
        var shown = note.FromPhone ? PhoneRepeats : note.IsChat ? null : repeats;
        if (shown?.Seen($"{note.App}|{note.Title}|{note.Sender}|{note.Text}", DateTime.UtcNow) == true)
        {
            Log.Write($"SKIP {note.App}: repeat");
            if (remembered) settings.Save();
            Changed?.Invoke();
            return;
        }
        var what = Announce(note);
        var appOn = settings.Apps.IsOn(note.App);
        var unwanted = appOn && settings.LeaveChats && (note.IsChat || note.FromPhone) ? "it is left to your phone" : Unwanted(what);
        var important = settings.IsImportant(note.App, note.Title) || HasMyWord(what);
        var why = unwanted ?? NotNow(important);
        what = what with { Important = important };
        var heard = new Heard(DateTime.Now, what, why, why != null && unwanted == null, note.FromPhone);
        if (appOn && unwanted == null && OtherWay(heard) is { } twin)
        {
            if (!twin.Missed || why != null)
            {
                twin.CameTwice = true;
                Log.Write($"SKIP {note.App}: it also came from {twin.What.App}");
                if (important && !twin.What.Important) RemindOf(note, twin.What with { Important = true }); // the chat has its star only here
                if (remembered) settings.Save();
                Changed?.Invoke(); // the window tells when the phone last sent something
                return;
            }
            // It was too early for the first one, but this one may be read.
            recent.Remove(twin);
            heard.CameTwice = true;
        }
        if (appOn) Add(heard);
        Last = $"{note.App}, {DateTime.Now:t}: " + (why == null ? "read aloud" : "not read, because " + why);
        if (why == null) speaker.Say(what, settings); else Log.Write($"SKIP {note.App}: {why}");
        if (important && unwanted == null) RemindOf(note, what);
        if (remembered) settings.Save();
        Changed?.Invoke();
    }

    void RemindOf(Note note, Announcement what)
    {
        if (settings.Remind) reminders[(note.App, note.Title)] = (note.Id, DateTime.Now + RemindAfter, what);
    }

    /// <summary>
    /// WhatsApp on the laptop and WhatsApp on the phone both bring the same message, a few seconds apart. It is the same one when the chat and
    /// the words are the same and one came through the phone. Each message only stands for one other, so "ok" and "ok" are still two.
    /// What is left to the phone was not read here, so then nothing counts as read.
    /// </summary>
    Heard? OtherWay(Heard now) => settings.LeaveChats ? null : recent.LastOrDefault(h =>
        h.FromPhone != now.FromPhone && !h.CameTwice && now.Time - h.Time < TimeSpan.FromMinutes(5)
        && Unwanted(h.What) == null && Logic.IsSameMessage(h.What, now.What));

    internal void Add(Heard h)
    {
        recent.Insert(0, h);
        if (recent.Count <= 50) return;
        // Busy groups that are switched off must not push out what the user wants to hear.
        var unwanted = recent.FindLastIndex(x => x.Why != null && !x.Missed);
        recent.RemoveAt(unwanted >= 0 ? unwanted : 50);
    }

    // ---- what the user asks for

    /// <summary>Reads what is in the notification centre now. Only the app and chat choices apply.</summary>
    public async Task<int?> ReadDrawer()
    {
        IReadOnlyList<UserNotification>? all;
        try { all = await Drawer(); }
        catch (Exception e) { Log.Write("ERROR " + e.Message); return null; }
        if (all == null) return null;
        var asked = Once(await Parse(all.OrderBy(n => n.CreationTime)));
        known?.UnionWith(all.Select(n => n.Id));
        Log.Write($"DRAWER {asked.Count}");
        ReadNow(asked);
        return asked.Count;
    }

    /// <summary>What the user wants to hear of these, and what came from the laptop and from the phone only once.</summary>
    internal List<Announcement> Once(IEnumerable<Note> notes)
    {
        var asked = new List<Heard>();
        foreach (var note in notes)
        {
            var what = Announce(note);
            if (Unwanted(what) != null || !note.IsChat && asked.Any(h => h.What == what)) continue;
            var other = asked.Find(h => h.FromPhone != note.FromPhone && !h.CameTwice && Logic.IsSameMessage(h.What, what));
            if (other != null) other.CameTwice = true; else asked.Add(new Heard(DateTime.Now, what, null, false, note.FromPhone));
        }
        return asked.Select(h => h.What).ToList();
    }

    public void ReadMissed() => ReadNow(Missed.Select(h => h.What).ToList());
    /// <summary>One message in full, also when only names are read.</summary>
    public void ReadAgain(Announcement what) => ReadNow(new[] { what with { NameOnly = false } });
    public void ReadLast() { if (speaker.Last is { } last) ReadNow(new[] { last }); }

    /// <summary>Reads what the user asks for, also when it should be quiet now, and then goes on with what was waiting.</summary>
    void ReadNow(IReadOnlyCollection<Announcement> asked)
    {
        if (asked.Count == 0) return;
        Quieten();
        // Nothing is said twice. "4 messages" is left out when all four are read now, but what was missed before was not one of them.
        var (left, missed) = (speaker.Stop(), Missed);
        var others = asked.Where(a => !missed.Any(h => Same(h.What, a))).ToList();
        var waiting = left.Where(w => w.App != Me && !asked.Any(a => Same(a, w)) && others.Count(a => Covers(w, a)) < w.Count).ToList();
        if (!asked.Any(a => a.App == Me)) CountAgain(left);
        foreach (var a in asked)
        {
            NotMissed(a);
            speaker.Say(a with { Asked = true }, settings);
        }
        foreach (var a in waiting) speaker.Say(a, settings);
        quiet = Always().ToList();
        Changed?.Invoke();
    }

    static bool Same(Announcement a, Announcement b) => (a.App, a.Chat, a.Sender, a.Text) == (b.App, b.Chat, b.Sender, b.Text);
    /// <summary>"4 messages" stands for four of that chat.</summary>
    static bool Covers(Announcement a, Announcement b) => a.Count > 1 ? (a.App, a.Chat, false) == (b.App, b.Chat, b.Important) : Same(a, b);

    /// <summary>Nobody has heard how many were missed, so it is told again later.</summary>
    void CountAgain(List<Announcement> left)
    {
        if (left.Any(a => a.App == Me)) foreach (var h in recent) h.Told = false;
    }

    void NotMissed(Announcement what)
    {
        foreach (var h in recent.Where(h => Same(h.What, what))) (h.Missed, h.Why) = (false, null);
    }

    /// <summary>Stops the voice, or only what matches. What it did not say to the end was not read after all.</summary>
    public void Stop(string why = "you stopped it", bool missed = false, Predicate<Announcement>? which = null)
    {
        var left = speaker.Stop(which);
        foreach (var a in left.AsEnumerable().Reverse()) // the newest first, like the list
        {
            // The message of a reminder came before, so only the reminder is said again later.
            if (a.Reminder is not { } id) foreach (var h in recent.Where(h => h.Why == null && Covers(a, h.What)).Take(a.Count).ToList()) (h.Why, h.Missed) = (why, missed);
            else if (missed && !reminders.ContainsKey((a.App, a.Chat))) reminders[(a.App, a.Chat)] = (id, DateTime.Now, a);
        }
        if (missed) CountAgain(left);
        if (left.Count > 0) Changed?.Invoke();
    }

    /// <summary>A quiet time is also for what was waiting when it began. What the user asks for while it is quiet goes on.</summary>
    public void Quieten()
    {
        var now = speaker.Busy ? Always().ToList() : new();
        if (now.Except(quiet).FirstOrDefault() is { } began) Stop(began, missed: true);
        quiet = now;
        if (now.Count == 0 && speaker.Busy && Often().FirstOrDefault() is { } why) Stop(why, missed: true, a => !a.Important && !a.Asked);
    }

    public void Forget()
    {
        recent.Clear();
        Changed?.Invoke();
    }

    public void Pause(DateTime until)
    {
        PausedUntil = until;
        Quieten();
        Changed?.Invoke();
    }

    // ---- reading later

    /// <summary>Reads important messages once more that are still in the notification centre after a while.</summary>
    /// <param name="fresh">What has just come in.</param>
    internal void Remind(List<Note> fresh)
    {
        if (!settings.Remind) reminders.Clear();
        foreach (var (chat, r) in reminders.Select(r => (r.Key, r.Value)).ToList())
        {
            // Teams has nothing in the notification centre, so its messages have the number 0.
            if (r.Id != 0 && known?.Contains(r.Id) != true)
            {
                // Gone, so the user has read it, unless WhatsApp has just put a newer message of this chat in its place.
                if (fresh.LastOrDefault(n => (n.App, n.Title) == chat) is { } newer) reminders[chat] = (newer.Id, r.Due, r.What);
                else reminders.Remove(chat);
            }
            else if (Unwanted(r.What) != null) reminders.Remove(chat);
            else if (r.Due <= DateTime.Now && NotNow(important: true) == null) // or later, when it may speak again
            {
                reminders.Remove(chat);
                NotMissed(r.What);
                speaker.Say(r.What with { Reminder = r.Id }, settings);
            }
        }
    }

    /// <summary>When the quiet time is over, tells what was missed: a few messages in full, or how many there are.</summary>
    void CatchUp()
    {
        if (!settings.CatchUp) return;
        var missed = Missed.Where(h => !h.Told).ToList();
        if (missed.Count == 0 || NotNow() != null) return;
        Log.Write($"CATCH UP {missed.Count}");
        if (missed.Count > 5) speaker.Say(new Announcement(Me, "", "", Logic.Missed(missed.Select(h => h.What.App).ToList())), settings);
        foreach (var h in missed)
        {
            h.Told = missed.Count > 5;
            if (h.Told) continue;
            NotMissed(h.What);
            speaker.Say(h.What, settings);
        }
        Changed?.Invoke();
    }

    // ---- understanding a notification

    Announcement Announce(Note note) => new(
        note.App, note.Title, note.Sender, note.Text, settings.NameOnly,
        settings.Otp && Logic.HidesCode(note.Title, note.Text, HasChatName(note.App, note.IsChat))) { IsChat = note.IsChat };

    bool Remember(Note note)
    {
        var met = note.FromPhone && settings.Meet(note.App, onLaptop: InstalledApps.Names.Contains(note.App));
        return settings.Remember(note.App, HasName(note.App, note.Title, note.Text, note.IsChat) && settings.Apps.IsOn(note.App) ? note.Title : "") || met;
    }

    /// <summary>The title is only a name. Phone Link passes on notifications of every kind, so there it can be part of the message.</summary>
    internal static bool HasChatName(string app, bool isChat) => isChat && app != PhoneApps.Link;

    /// <summary>False when the title holds a code. That must not be shown or kept.</summary>
    internal static bool HasName(string app, string title, string text, bool isChat) => title.Length > 0 && (HasChatName(app, isChat) || !Logic.CodeInTitle(title, text));

    /// <summary>Takes notifications apart. Those from the phone get the name of the app on the phone.</summary>
    static async Task<List<Note>> Parse(IEnumerable<UserNotification> notifications)
    {
        var all = notifications.ToList();
        var phone = all.Where(PhoneApps.Sent).Select(n => n.Id).ToList();
        var names = phone.Count > 0 ? await PhoneApps.Names(phone) : new();
        return all.Select(n => Parse(n, phone.Contains(n.Id), names.TryGetValue(n.Id, out var app) ? app : null)).OfType<Note>().ToList();
    }

    static Note? Parse(UserNotification n, bool fromPhone, string? phoneApp)
    {
        try { return Describe(n, fromPhone, phoneApp); }
        catch (Exception e) { Log.Write("SKIP unreadable: " + e.Message); return null; }
    }

    static Note? Describe(UserNotification n, bool fromPhone, string? phoneApp)
    {
        string app = "", id = "";
        // Windows cannot name some older desktop programs.
        try { app = n.AppInfo.DisplayInfo.DisplayName ?? ""; id = n.AppInfo.AppUserModelId ?? ""; }
        catch (Exception e) when (e is COMException or NullReferenceException or ArgumentException) { }
        if (id.Contains("NotificationReader") || app == Me) return null;

        var texts = n.Notification.Visual.Bindings
            .Select(b => b.GetTextElements().Select(t => (t.Text ?? "").Trim()).Where(t => t.Length > 0).ToList())
            .FirstOrDefault(t => t.Count > 0);
        if (texts == null) return null;
        if (fromPhone && PhoneApps.Which(phoneApp, texts) is { } sender) return FromPhone(n.Id, sender, texts);
        app = app.Trim();
        // In a group, Telegram writes the group, the sender and the message.
        if (texts.Count == 3 && app.StartsWith("Telegram", StringComparison.OrdinalIgnoreCase))
            return new Note(n.Id, app, Logic.ChatName(Logic.Plain(texts[0])), Logic.Plain(texts[1]), Logic.Plain(texts[2]), IsChat: true);
        var title = texts.Count > 1 ? texts[0] : "";
        var text = string.Join(". ", texts.Skip(texts.Count > 1 ? 1 : 0));
        return Logic.IsChatApp(app) ? Message(n.Id, app, title, text)
            : new Note(n.Id, app, Logic.ChatName(Logic.Plain(title)), "", Logic.Plain(text), IsChat: false);
    }

    /// <summary>Phone Link writes the app, the title and the text. Sometimes it leaves out the app.</summary>
    internal static Note? FromPhone(uint id, string app, List<string> texts)
    {
        if (texts.Count > 1 && Logic.Plain(texts[0]).Equals(app, StringComparison.OrdinalIgnoreCase)) texts = texts.Skip(1).ToList();
        var title = texts.Count > 1 ? Logic.Plain(texts[0]) : "";
        var text = string.Join(". ", texts.Skip(texts.Count > 1 ? 1 : 0));
        if (!Logic.IsChatApp(app) || Logic.CodeWithTitle(title, text)) return new Note(id, app, Logic.ChatName(title), "", Logic.Plain(text), IsChat: false, FromPhone: true);
        if (Logic.IsNoMessage(app, title, text)) return null;
        var (group, who) = Logic.FromTitle(title);
        return who.Length > 0 ? new Note(id, app, group, who, Logic.Plain(text), IsChat: true, FromPhone: true) : Message(id, app, title, text) with { FromPhone = true };
    }

    static Note Message(uint id, string app, string title, string text, bool isGroup = false)
    {
        var chat = Logic.ChatName(Logic.Plain(title));
        var (sender, message) = Logic.FromGroup(text, isGroup || chat.Length > 0 && Logic.Plain(text).StartsWith(chat + ":", StringComparison.Ordinal));
        // "Login code: 4829" under "Login code" is no person. Without its start, nobody would know that it is a code.
        if (sender == chat && Logic.HidesCode("", text, isChat: true) && !Logic.HidesCode("", message, isChat: true)) message = Logic.Plain(text);
        // WhatsApp also writes the name before the message when the person is not in the contacts. That is not a group.
        return new Note(id, app, chat, sender == chat ? "" : sender, message, IsChat: true);
    }

    // ---- why something is not read, in words for the window

    static string About(Announcement a) => $"{(a.IsChat ? a.Sender : a.Chat)} {a.Text}";
    bool HasMyWord(Announcement a) => Logic.HasWord(About(a), Logic.Words(settings.Words));

    /// <summary>The user does not want to hear this one, now or later.</summary>
    string? Unwanted(Announcement a) =>
        !settings.Apps.IsOn(a.App) ? "this app is switched off"
        : HasMyWord(a) ? null
        : !settings.ChatOn(a.App, a.Chat) && !settings.IsTyped(a.App, a.Sender) ? "this chat is switched off"
        : settings.SkipGroups && a.Sender.Length > 0 && !settings.IsChosen(a.App, a.Chat) ? "group chats are skipped"
        : Logic.HasWord(About(a), Logic.Words(settings.Skip)) ? "it has a word you skip"
        : null;

    /// <summary>This is not the moment to speak.</summary>
    string? NotNow(bool important = false) => Always().FirstOrDefault() ?? (important ? null : Often().FirstOrDefault());

    /// <summary>Reasons to be quiet now that count for every message.</summary>
    IEnumerable<string> Always()
    {
        if (!settings.Enabled) yield return "reading is switched off";
        if (Paused) yield return "you paused it";
        if (settings.QuietLocked && locked) yield return "the laptop was locked";
        if (settings.QuietMic && Device.MicrophoneInUse()) yield return "the microphone was in use";
        if (settings.Headphones && !Device.HasHeadphones()) yield return "no headphones were connected";
        if (Device.Muted()) yield return "the sound was off";
    }

    /// <summary>Reasons to be quiet now that do not count for important messages.</summary>
    IEnumerable<string> Often()
    {
        if (settings.QuietDnd && Device.DoNotDisturb()) yield return "Do not disturb was on";
        if (settings.QuietUsing && Device.InUse()) yield return "you were using the laptop";
        var now = DateTime.Now.TimeOfDay;
        if (settings.Quiet && Logic.InQuietHours((int)now.TotalMinutes, settings.QuietStart, settings.QuietEnd)) yield return "it was quiet hours";
    }

    public void Dispose() { timer.Stop(); signTimer.Stop(); teamsTimer.Stop(); SystemEvents.SessionSwitch -= OnSession; }
}
