using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace NotificationReader;

public partial class MainWindow : Window
{
    readonly Settings settings;
    readonly Speaker speaker;
    readonly Reader reader;
    CheckBox enabled = null!;
    TextBlock status = null!, last = null!, apps = null!;
    Button fix = null!, recent = null!, pause = null!;
    string? voiceProblem;
    bool dark;

    /// <summary>Raised when the window is closed but the app keeps running.</summary>
    public event Action? Hidden;

    public MainWindow(Settings settings, Speaker speaker, Reader reader)
    {
        this.settings = settings;
        this.speaker = speaker;
        this.reader = reader;
        InitializeComponent();
        UseTheme(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0);
        BuildMain();
        reader.Changed += Refresh;
        Activated += (_, _) => ShowPhone();
        speaker.VoiceChanged += problem => Dispatcher.BeginInvoke(new Action(() => { voiceProblem = problem; Refresh(); }));
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(new Action(() =>
                UseTheme(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0)));
        };
    }

    public void Open()
    {
        Refresh();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void SetEnabled(bool on)
    {
        settings.Enabled = on;
        settings.Save();
        reader.Quieten();
        Refresh();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
        Hidden?.Invoke();
        base.OnClosing(e);
    }

    // ---- main page

    void BuildMain()
    {
        Main.Children.Clear();
        Main.Children.Add(new TextBlock { Text = "Notification Reader", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 12) });

        var top = Card(Main);
        enabled = Toggle(top, "Read notifications aloud", null, settings.Enabled, SetEnabled);
        status = Note(top, "");
        last = Note(top, "");
        fix = Action(top, "Open Windows settings", true, () => Browse("ms-settings:privacy-notifications"));
        Pair(top,
            Button("Read my notifications now", true, async () =>
            {
                var count = await reader.ReadDrawer();
                if (count == 0) { last.Text = "Nothing to read right now."; last.Visibility = Visibility.Visible; }
            }),
            Button("Stop talking", false, () => reader.Stop()), first: 1.6);
        recent = Button("Recent", false, () => ShowPage("Recent"));
        pause = Button("Pause", false, () => { if (reader.Paused) reader.Pause(DateTime.MinValue); else ShowPage("Pause"); });
        Pair(top, recent, pause, first: 1.6);

        var pages = Card(Main, "Settings");
        apps = Row(pages, "Apps and chats", "", () => ShowPage("Apps and chats"));
        foreach (var (title, about) in new[]
        {
            ("What you hear", "Codes, long messages, reminders and your own words"),
            ("Quiet times", "Do not disturb, calls, the lock screen and quiet hours"),
            ("Voice", "Choose the voice, its speed, its volume and shortcut keys"),
            ("Phone and laptop", "Hear your phone here, and use the same choices on both"),
            ("Start and updates", "Start with Windows, and new versions"),
        }) Row(pages, title, about, () => ShowPage(title));

        Note(Main, "Your messages stay on this laptop. This app never uses the internet.").Margin = new Thickness(4, 20, 4, 0);
        Refresh();
    }

    void Refresh()
    {
        enabled.IsChecked = settings.Enabled;
        status.Text = reader.Problem ?? voiceProblem
            ?? (!settings.Enabled ? "Reading is switched off."
            : reader.Paused ? $"Paused until {reader.PausedUntil:t}."
            : !settings.Apps.Default ? "Reading only the apps you chose."
            : "Reading every notification that arrives on this laptop.");
        last.Text = "Last notification: " + reader.Last;
        last.Visibility = reader.Last.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        fix.Visibility = reader.Problem != null ? Visibility.Visible : Visibility.Collapsed;
        var missed = reader.Missed.Count;
        Rename(recent, missed == 0 ? "Recent" : $"Recent ({missed} missed)");
        Rename(pause, reader.Paused ? "Go on reading" : "Pause");
        apps.Text = !settings.Apps.Default ? (settings.Apps.On.Count == 0 ? "No app is read" : "Only " + string.Join(", ", settings.Apps.On))
            : settings.Apps.Off.Count == 0 ? "Every app is read"
            : "Not read: " + string.Join(", ", settings.Apps.Off);
        if (SubPage.Visibility == Visibility.Visible && SubTitle.Text == "Recent") DrawPage();
        ShowPhone();
    }

    // ---- the pages behind it

    internal void ShowPage(string title)
    {
        SubTitle.Text = title;
        if (title == "Apps and chats") LoadApps();
        DrawPage();
        SubScroll.ScrollToTop();
        MainPage.Visibility = Visibility.Collapsed;
        SubPage.Visibility = Visibility.Visible;
        ShowPhone();
    }

    void DrawPage()
    {
        Sub.Children.Clear();
        switch (SubTitle.Text)
        {
            case "Recent": BuildRecent(); break;
            case "Pause": BuildPause(); break;
            case "Apps and chats": BuildChoices(); break;
            case "What you hear": BuildWhatYouHear(); break;
            case "Quiet times": BuildQuietTimes(); break;
            case "Voice": BuildVoice(); break;
            case "Phone and laptop": BuildPhoneAndLaptop(); break;
            case "Start and updates": BuildStart(); break;
        }
    }

    void Back(object sender, RoutedEventArgs e) => ShowMain();

    internal void ShowMain()
    {
        SubPage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        Refresh();
    }

    void BuildRecent()
    {
        Note(Sub, reader.Recent.Count == 0
            ? "Nothing yet. New notifications appear here."
            : "Click one to hear it in full, or the dots to choose what is read from now on. This list is never saved, so it is empty after a restart.").Margin = new Thickness(4, 0, 4, 8);
        if (reader.Recent.Count == 0) return;
        var missed = reader.Missed.Count;
        if (missed > 0) Action(Sub, $"Read what I missed ({missed})", true, reader.ReadMissed);
        var card = Card(Sub);
        foreach (var h in reader.Recent)
        {
            var a = h.What;
            var chat = !a.Hidden || Reader.HasName(a.App, a.Chat, a.Text, a.IsChat) ? a.Chat : "";
            var text = (a.Sender.Length > 0 ? a.Sender + ": " : "") + (a.Hidden ? "a code" : a.Text);
            var lines = new StackPanel();
            lines.Children.Add(Small(string.Join(" · ", new[] { a.App, chat }.Where(s => s.Length > 0).Distinct())));
            lines.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 58, Margin = new Thickness(0, 2, 0, 2) });
            lines.Children.Add(Small($"{h.Time:t} · " + (h.Why == null ? "Read aloud" : "Not read, because " + h.Why)));
            var row = new DockPanel();
            var more = new Button { Style = (Style)FindResource("More") };
            AutomationProperties.SetName(more, $"Choices for {a.App} {chat}".Trim());
            more.Click += (_, _) => OpenChoices(more, a);
            DockPanel.SetDock(more, Dock.Right);
            row.Children.Add(more);
            AddRow(row, $"{a.App} {chat} {text}", lines, () => reader.ReadAgain(a));
            card.Children.Add(row);
        }
        Action(Sub, "Clear this list", false, reader.Forget);
    }

    internal ContextMenu? Choices;

    /// <summary>The choices for the chat and the app of a message that just came in.</summary>
    void OpenChoices(Button at, Announcement a)
    {
        var menu = Choices = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom, FontSize = 14 };
        void Add(string name, bool on, Action<bool> change)
        {
            var item = new MenuItem { Header = new TextBlock { Text = name }, IsCheckable = true, IsChecked = on };
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) => { change(item.IsChecked); settings.Save(); Refresh(); };
            menu.Items.Add(item);
        }
        if (Reader.HasName(a.App, a.Chat, a.Text, a.IsChat))
        {
            var skipped = settings.SkipGroups && a.Sender.Length > 0;
            if (!settings.IsTyped(a.App, a.Chat))
                Add($"Read {a.Chat}", skipped ? settings.IsChosen(a.App, a.Chat) : settings.ChatOn(a.App, a.Chat), on =>
                {
                    settings.ChatRule(a.App).Set(a.Chat, on);
                    // While group chats are skipped, only a star makes a difference.
                    if (!on || skipped) settings.SetImportant(a.App, a.Chat, on);
                });
            Add("Important, also in quiet times", settings.IsImportant(a.App, a.Chat), on => settings.SetImportant(a.App, a.Chat, on));
            menu.Items.Add(new Separator());
        }
        Add($"Read {a.App}", settings.Apps.IsOn(a.App), on => settings.Apps.Set(a.App, on));
        menu.IsOpen = true;
    }

    void BuildPause()
    {
        var now = DateTime.Now;
        var card = Card(Sub);
        foreach (var (name, until) in new[]
        {
            ("30 minutes", now.AddMinutes(30)), ("1 hour", now.AddHours(1)), ("2 hours", now.AddHours(2)),
            ("Until the morning", now.Date.AddHours(now.Hour < 7 ? 7 : 24 + 7)),
        }) Row(card, name, $"Reading goes on at {until:t}", () => { reader.Pause(until); ShowMain(); });
    }

    // ---- which apps and chats

    /// <summary>The installed apps, and whether each one has sent something before. Empty until Windows has listed them.</summary>
    Dictionary<string, bool> installed = new();
    /// <summary>The apps of a phone that is linked to the laptop, or was before.</summary>
    List<string> onPhone = new();
    StackPanel appList = null!;
    string find = "";
    bool showAll, showPhone;
    internal Func<Task<(Dictionary<string, bool> Laptop, List<string> Phone)>> FindApps = InstalledApps.Find;

    async void LoadApps()
    {
        (find, showAll, showPhone) = ("", false, false);
        var (found, phone) = await FindApps();
        var isNew = !new HashSet<string>(found.Keys).SetEquals(installed.Keys) || !new HashSet<string>(phone).SetEquals(onPhone);
        (installed, onPhone) = (found, phone);
        foreach (var app in found.Where(a => a.Value)) isNew |= settings.Remember(app.Key, "");
        foreach (var app in phone) isNew |= settings.Meet(app, onLaptop: found.ContainsKey(app));
        if (!isNew) return;
        settings.Save();
        if (SubPage.Visibility == Visibility.Visible && SubTitle.Text == "Apps and chats") FillApps();
    }

    void BuildChoices()
    {
        var top = Card(Sub);
        Toggle(top, "Read every app",
            settings.Apps.Default ? "Switch off the apps you do not want." : "Only the apps you switch on are read.",
            settings.Apps.Default, v => { settings.Apps.Default = v; DrawPage(); });
        Toggle(top, "Skip group chats", "In WhatsApp, Teams, Telegram and the chat apps on your phone. Still read: groups with a star, groups you chose while \"Read every chat\" is off, and messages with one of your words.",
            settings.SkipGroups, v => { settings.SkipGroups = v; FillApps(); });
        var box = Box("Find an app", find);
        box.TextChanged += (_, _) => { find = box.Text; FillApps(); };
        Sub.Children.Add(new TextBlock { Text = "Find an app", Style = (Style)FindResource("Heading") });
        Sub.Children.Add(box);
        Sub.Children.Add(appList = new StackPanel());
        FillApps();
    }

    void FillApps()
    {
        appList.Children.Clear();
        var looking = find.Trim().Length > 0;
        List<string> Found(IEnumerable<string> names) =>
            names.Where(n => n.IndexOf(find.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        void Section(string title, List<string> names)
        {
            if (names.Count == 0) return;
            appList.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Heading") });
            foreach (var app in names) AppCard(app);
        }
        // Apps that sent something, and apps the user switched on or off.
        var known = settings.Seen.Keys.Union(settings.Apps.On).Union(settings.Apps.Off).ToList();
        var yours = Found(known).OrderBy(a => !settings.Apps.IsOn(a)).ToList();
        var phone = Found(onPhone.Except(known));
        var others = Found(installed.Keys.Except(known).Except(onPhone));
        void More(string title, List<string> names, bool show, string button, Action open)
        {
            if (looking || show) Section(title, names);
            else if (names.Count > 0) Action(appList, button, false, () => { open(); FillApps(); }).Margin = new Thickness(0, 12, 0, 0);
        }
        Section("Your apps", yours);
        More("Apps on your phone", phone, showPhone, $"Show {phone.Count} {(phone.Count == 1 ? "app" : "apps")} on your phone", () => showPhone = true);
        More("Other apps on this laptop", others, showAll, $"Show {others.Count} more apps", () => showAll = true);
        if (yours.Count + phone.Count + others.Count == 0)
            Note(appList, looking ? "No app has this name." : "No apps yet. An app appears here after its first notification.");
    }

    void AppCard(string app)
    {
        var card = Card(appList);
        ((Border)card.Parent).Margin = new Thickness(0, 0, 0, 8);
        var chats = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 0, 0, 0) };
        var kinds = Kind(app) + "s";
        Button more = null!;
        void Open(bool show)
        {
            chats.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) BuildChats(chats, app); else chats.Children.Clear();
            more.Content = Words($"{(show ? "Hide" : "Choose")} {kinds}");
            AutomationProperties.SetName(more, $"{(show ? "Hide" : "Choose")} {kinds} in {app}");
        }
        var about = Logic.IsBrowser(app) ? "Also the websites that send notifications through it."
            : app == PhoneApps.Link ? "Only what Phone Link says itself. Each app on your phone has its own switch, and a new one starts with this choice."
            : !onPhone.Contains(app) ? null : installed.ContainsKey(app) ? "On this laptop and on your phone." : "On your phone.";
        Toggle(card, app, about, settings.Apps.IsOn(app), v =>
        {
            settings.Apps.Set(app, v);
            more.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            if (!v) Open(false);
        });
        more = Action(card, "", false, () => Open(chats.Visibility != Visibility.Visible));
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.Visibility = settings.Apps.IsOn(app) ? Visibility.Visible : Visibility.Collapsed;
        Open(false);
        card.Children.Add(chats);
    }

    static string Kind(string app) => Logic.IsChatApp(app) ? "chat" : "sender";

    void BuildChats(StackPanel panel, string app)
    {
        panel.Children.Clear();
        var rule = settings.ChatRule(app);
        var kind = Kind(app);
        var list = new StackPanel();
        Toggle(panel, $"Read every {kind}",
            rule.Default ? $"New {kind}s are read too. Switch this off to hear only the ones you choose." : "Only the ones you choose are read.",
            rule.Default, v => { rule.Default = v; BuildChats(panel, app); });
        if (!rule.Default)
            Field(panel, kind == "chat" ? "Chats, groups or people" : "Senders",
                "Type names, with commas between them. One word of a name is enough. For example: " + (kind == "chat" ? "Family, Ravi, Project team" : "Ravi, Accounts"),
                settings.Typed.TryGetValue(app, out var names) ? names : "", v => { settings.Typed[app] = v; FillChats(list, app); });
        panel.Children.Add(list);
        FillChats(list, app);
    }

    void FillChats(StackPanel list, string app)
    {
        list.Children.Clear();
        var rule = settings.ChatRule(app);
        if (!settings.Seen.TryGetValue(app, out var seen) || seen.Count == 0)
        {
            Note(list, $"This list is still empty. Each {Kind(app)} appears here after its next notification.");
            return;
        }
        Note(list, (rule.Default ? "" : "Or choose from this list. ") + "Give important ones a star. They are read even in quiet times.");
        if (rule.Default && settings.SkipGroups && (app == "WhatsApp" || app == TeamsPopups.App || app.StartsWith("Telegram", StringComparison.OrdinalIgnoreCase) || onPhone.Contains(app) && Logic.IsChatApp(app)))
            Note(list, "Group chats are skipped now, even when their switch is on here. Give a group a star to hear it.");
        foreach (var chat in seen.OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            var row = new DockPanel();
            var star = new ToggleButton { IsChecked = settings.IsImportant(app, chat), Style = (Style)FindResource("Star") };
            AutomationProperties.SetName(star, $"{chat} is important");
            row.Children.Add(star);
            var typed = settings.IsTyped(app, chat);
            var read = Toggle(row, chat, typed ? "Read because of the names above" : null, settings.ChatOn(app, chat), v => { rule.Set(chat, v); if (!v) star.IsChecked = false; });
            read.IsEnabled = !typed;
            void Mark(bool important)
            {
                settings.SetImportant(app, chat, important);
                read.IsChecked = settings.ChatOn(app, chat);
                settings.Save();
            }
            star.Checked += (_, _) => Mark(true);
            star.Unchecked += (_, _) => Mark(false);
            list.Children.Add(row);
        }
    }

    void BuildWhatYouHear()
    {
        var what = Card(Sub);
        Toggle(what, "Say only who it is from", "Not the message itself.", settings.NameOnly, v => settings.NameOnly = v);
        Toggle(what, "Keep it short", "Long messages are cut. Many messages from one chat become one sentence.", settings.Short, v => settings.Short = v);
        Toggle(what, "Leave out emojis", null, settings.NoEmoji, v => settings.NoEmoji = v);
        Toggle(what, "Hide OTPs and codes", "Passwords too. You hear who sent it, but not the code.", settings.Otp, v => settings.Otp = v);
        Toggle(what, "Remind me of important messages", "You hear them once more after 5 minutes if they are still in the notification centre or, for Teams, if you did not open Teams.", settings.Remind, v => settings.Remind = v);

        var words = Card(Sub, "Your words");
        Field(words, "Words to listen for", "A message with one of these words is read even in quiet times, and even from a chat you switched off. Put commas between the words.", settings.Words, v => settings.Words = v);
        Field(words, "Words to skip", "A message with one of these words is not read. For example: sale, offer", settings.Skip, v => settings.Skip = v);
        Field(words, "Say it another way", "Short forms in chats, and names. One on each line.", settings.SayAs, v => settings.SayAs = v, lines: 6);
    }

    void BuildQuietTimes()
    {
        var quiet = Card(Sub);
        Toggle(quiet, "Only with headphones", "With a cable, USB or Bluetooth. A loudspeaker does not count.", settings.Headphones, v => settings.Headphones = v);
        Toggle(quiet, "Obey Do not disturb", "Windows also turns it on for full-screen films, games and presentations.", settings.QuietDnd, v => settings.QuietDnd = v);
        Toggle(quiet, "Stay quiet while the laptop is locked", null, settings.QuietLocked, v => settings.QuietLocked = v);
        Toggle(quiet, "Stay quiet while the microphone is in use", "Keeps your messages out of calls.", settings.QuietMic, v => settings.QuietMic = v);
        Toggle(quiet, "Stay quiet while I am using the laptop", "It reads again after a minute without the keyboard and the mouse.", settings.QuietUsing, v => settings.QuietUsing = v);
        Toggle(quiet, "Quiet hours", null, settings.Quiet, v => settings.Quiet = v);
        Pair(quiet,
            Time("From", settings.QuietStart, v => settings.QuietStart = v),
            Time("Until", settings.QuietEnd, v => settings.QuietEnd = v));
        Note(Sub, "Important chats and messages with one of your words are read even in quiet times, but not while the laptop is locked, the microphone is in use or the sound is off. Give a chat its star under Apps and chats.").Margin = new Thickness(4, 12, 4, 0);

        Toggle(Card(Sub, "Afterwards"), "Tell me what I missed", "As soon as the quiet time is over, for example when you unlock the laptop or a call ends. You can also find it all under Recent.", settings.CatchUp, v => settings.CatchUp = v);
    }

    void BuildVoice()
    {
        var voice = Card(Sub);
        var voices = new List<(string Name, string Id)> { ("Automatic voice", "") };
        voices.AddRange(Speaker.Voices().Select(v => ($"{v.DisplayName} ({LanguageOf(v.Language)})", v.Id)));
        var pick = Pick("Voice", voices, settings.Voice, v => settings.Voice = v);
        pick.Margin = new Thickness(0, 6, 0, 6);
        voice.Children.Add(pick);
        Slide(voice, "Speed", 50, 200, settings.Speed, v => settings.Speed = v);
        Slide(voice, "Volume", 10, 100, settings.Volume, v => settings.Volume = v);
        Action(voice, "Test voice", true, () => reader.ReadAgain(new Announcement("WhatsApp", "Family", "Ravi", "This is how your messages will sound.")));

        var keys = Card(Sub, "Shortcut keys, in every program");
        Note(keys, "Ctrl + Alt + S stops the voice while it is talking.");
        Toggle(keys, "Ctrl + Alt + L says the last one again", "Leave this off if another program uses these keys.", settings.LastKey, v => settings.LastKey = v);
        Toggle(keys, "Ctrl + Alt + R reads my notifications now", "Leave this off if another program uses these keys.", settings.ReadKey, v => settings.ReadKey = v);
    }

    TextBlock? phoneSign;

    /// <summary>When the phone last sent something. The user looks here to see whether the connection works.</summary>
    void ShowPhone()
    {
        if (phoneSign == null || SubPage.Visibility != Visibility.Visible || SubTitle.Text != "Phone and laptop") return;
        phoneSign.Text = PhoneApps.Last() is { } time ? $"Your phone last sent something on {time:d MMMM yyyy} at {time:t}." : "No phone has sent anything to this laptop yet.";
    }

    void BuildPhoneAndLaptop()
    {
        var phone = Card(Sub, "Hear your phone on this laptop");
        Note(phone, "Microsoft's Phone Link shows the notifications of an Android phone here, and this app reads them aloud. The phone itself does not need this app.");
        Note(phone, "1. Open Phone Link, choose Android and connect your phone.");
        Note(phone, "2. In Phone Link, go to Settings, Features, Notifications and switch them on. Choose View apps and set each app you want to hear to Feed and Banner.");
        Note(phone, "3. In this app, open Apps and chats and switch on the same apps. A message that also comes from an app on the laptop is read only once.");
        Note(phone, "An app appears in both lists after its first notification, so let someone send you a message first.");
        Pair(phone, Button("Open Phone Link", true, OpenPhoneLink), Button("Apps and chats", false, () => ShowPage("Apps and chats")));
        phoneSign = Note(phone, "");
        Note(phone, "If a company manages the phone, its IT admin decides whether this is allowed.");

        var both = Card(Sub, "When this app is also on the phone");
        Toggle(both, "My phone reads chat apps", "Turn this on while WhatsApp, Telegram and similar apps are read by your phone, so nothing is read twice. Then this laptop also leaves out what comes through Phone Link.", settings.LeaveChats, v => settings.LeaveChats = v);
        Note(both, "Copy your choices to the phone app, or bring them from it.");
        Pair(both, Button("Save settings", false, SaveFile), Button("Load settings", false, LoadFile));
    }

    void BuildStart()
    {
        Toggle(Card(Sub), "Start with Windows", "It waits near the clock, without opening this window.", Program.StartsWithWindows, v => Program.StartsWithWindows = v);
        var updates = Card(Sub, "New versions");
        Note(updates, $"You have version {GetType().Assembly.GetName().Version.ToString(3)}.");
        Action(updates, "Look for updates", false, () => Browse("https://github.com/DeepakJaggupalli/notification-reader/releases/latest"));
        Note(updates, "This opens your browser. Download NotificationReader.exe there and open it. It offers to take the place of this version, and your choices stay. The app itself never uses the internet.");
    }

    void OpenPhoneLink()
    {
        try { Browse("ms-phone:"); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { Say("Phone Link is not on this laptop. You can get it from the Microsoft Store."); }
    }

    static void Browse(string address) => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });

    void SaveFile()
    {
        var d = new SaveFileDialog { FileName = "notification-reader-settings.json", Filter = "Settings file|*.json" };
        if (d.ShowDialog(this) != true) return;
        try { File.WriteAllText(d.FileName, settings.Export()); Say("Settings saved. Open this file in the phone app."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("The file could not be saved."); }
    }

    void LoadFile()
    {
        var d = new OpenFileDialog { Filter = "Settings file|*.json|All files|*.*" };
        if (d.ShowDialog(this) != true) return;
        try { settings.Import(File.ReadAllText(d.FileName)); }
        catch (Exception) { Say("This is not a Notification Reader settings file. Nothing was changed."); return; }
        Refresh();
        Say("Settings loaded.");
    }

    void Say(string message) => MessageBox.Show(this, message, Title);

    // ---- building blocks

    StackPanel Card(Panel parent, string? title = null)
    {
        if (title != null)
        {
            parent.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Heading") });
        }
        var panel = new StackPanel();
        parent.Children.Add(new Border { Style = (Style)FindResource("CardBox"), Child = panel });
        return panel;
    }

    CheckBox Toggle(Panel parent, string label, string? note, bool on, Action<bool> change)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (note != null) text.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("Note"), Margin = new Thickness(0, 2, 0, 0) });
        var box = new CheckBox { Content = text, IsChecked = on, Style = (Style)FindResource("Toggle") };
        AutomationProperties.SetName(box, label);
        if (note != null) AutomationProperties.SetHelpText(box, note);
        // Not Click: screen readers switch the box without clicking it.
        void Changed(bool value) { change(value); settings.Save(); }
        box.Checked += (_, _) => Changed(true);
        box.Unchecked += (_, _) => Changed(false);
        parent.Children.Add(box);
        return box;
    }

    TextBlock Small(string text) => new() { Text = text, Style = (Style)FindResource("Note") };

    TextBlock Note(Panel parent, string text)
    {
        var t = Small(text);
        t.Margin = new Thickness(0, 4, 0, 6);
        parent.Children.Add(t);
        return t;
    }

    /// <summary>A line in a card that opens something. Returns its second text.</summary>
    TextBlock Row(Panel parent, string name, string about, Action click)
    {
        var second = Small(about);
        second.Margin = new Thickness(0, 2, 0, 0);
        var lines = new StackPanel();
        lines.Children.Add(new TextBlock { Text = name });
        lines.Children.Add(second);
        AddRow(parent, name, lines, click);
        return second;
    }

    void AddRow(Panel parent, string name, UIElement content, Action click)
    {
        var b = new Button { Content = content, Style = (Style)FindResource("Row") };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        parent.Children.Add(b);
    }

    /// <summary>A box to type in. Every change is kept at once.</summary>
    void Field(Panel parent, string label, string about, string value, Action<string> change, int lines = 1)
    {
        parent.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 0) });
        Note(parent, about);
        var box = Box(label, value, lines);
        box.TextChanged += (_, _) => { change(box.Text.Replace("\r\n", "\n")); settings.Save(); };
        parent.Children.Add(box);
    }

    TextBox Box(string name, string value, int lines = 1)
    {
        var box = new TextBox { Text = value, AcceptsReturn = lines > 1, MinLines = lines, MaxLines = 10, Style = (Style)FindResource("Field") };
        AutomationProperties.SetName(box, name);
        return box;
    }

    void Slide(Panel parent, string label, int min, int max, int value, Action<int> change)
    {
        var text = new TextBlock { Text = $"{label}: {value}%", Margin = new Thickness(0, 8, 0, 0) };
        parent.Children.Add(text);
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 5, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 25, Margin = new Thickness(0, 4, 0, 8) };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) => { change((int)e.NewValue); text.Text = $"{label}: {(int)e.NewValue}%"; settings.Save(); };
        parent.Children.Add(slider);
    }

    Button Button(string label, bool primary, Action click)
    {
        var b = new Button { Content = Words(label), Style = (Style)FindResource(primary ? "Primary" : "Secondary") };
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click();
        return b;
    }

    static void Rename(Button b, string label)
    {
        b.Content = Words(label);
        AutomationProperties.SetName(b, label);
    }

    static TextBlock Words(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };

    Button Action(Panel parent, string label, bool primary, Action click)
    {
        var b = Button(label, primary, click);
        b.Margin = new Thickness(0, 6, 0, 6);
        parent.Children.Add(b);
        return b;
    }

    static void Pair(Panel parent, UIElement a, UIElement b, double first = 1)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(first, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 2);
        grid.Children.Add(a);
        grid.Children.Add(b);
        parent.Children.Add(grid);
    }

    ComboBox Time(string label, int minutes, Action<int> change)
    {
        string Text(int m) => $"{label} {DateTime.Today.AddMinutes(m):t}";
        var times = Enumerable.Range(0, 48).Select(i => i * 30).Concat(new[] { minutes }).Distinct().OrderBy(m => m);
        return Pick(label, times.Select(m => (Text(m), m.ToString(CultureInfo.InvariantCulture))).ToList(),
            minutes.ToString(CultureInfo.InvariantCulture), v => change(int.Parse(v, CultureInfo.InvariantCulture)));
    }

    ComboBox Pick(string name, List<(string Name, string Id)> items, string selected, Action<string> change)
    {
        var box = new ComboBox { Style = (Style)FindResource("Picker") };
        AutomationProperties.SetName(box, name);
        foreach (var i in items) box.Items.Add(new ComboBoxItem { Content = i.Name, Tag = i.Id });
        box.SelectedIndex = Math.Max(0, items.FindIndex(i => i.Id == selected));
        box.SelectionChanged += (_, _) => { change((string)((ComboBoxItem)box.SelectedItem).Tag); settings.Save(); };
        return box;
    }

    static string LanguageOf(string tag)
    {
        try { return CultureInfo.GetCultureInfo(tag).EnglishName.Replace("(", "- ").Replace(")", ""); }
        catch (CultureNotFoundException) { return tag; }
    }

    // ---- colours

    internal void UseTheme(bool useDark)
    {
        dark = useDark;
        void Set(string key, string light, string night) =>
            Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
        Set("Bg", "#F5F6F4", "#111513");
        Set("Card", "#FFFFFF", "#1B211E");
        Set("Line", "#DDE2DF", "#2F3834");
        Set("Text", "#1B1F1D", "#E8EDEA");
        Set("Muted", "#56605B", "#A3AFA8");
        Set("Accent", "#0B6E4F", "#5CC9A0");
        Set("OnAccent", "#FFFFFF", "#06281C");
        PaintTitleBar();
    }

    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); PaintTitleBar(); }

    void PaintTitleBar()
    {
        var window = new WindowInteropHelper(this).Handle;
        if (window == IntPtr.Zero) return;
        var on = dark ? 1 : 0;
        DwmSetWindowAttribute(window, 20, ref on, 4); // dark title bar, ignored by older Windows
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
