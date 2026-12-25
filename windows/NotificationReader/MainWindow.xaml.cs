using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
        if (!on) speaker.Stop();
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
            Button("Stop talking", false, speaker.Stop), first: 1.6);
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
            ("Phone and laptop", "Use the same choices on both, and hear nothing twice"),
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
    }

    // ---- the pages behind it

    internal void ShowPage(string title)
    {
        SubTitle.Text = title;
        DrawPage();
        SubScroll.ScrollToTop();
        MainPage.Visibility = Visibility.Collapsed;
        SubPage.Visibility = Visibility.Visible;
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
            : "Click one to hear it in full. This list is never saved, so it is empty after a restart.").Margin = new Thickness(4, 0, 4, 8);
        if (reader.Recent.Count == 0) return;
        var missed = reader.Missed.Count;
        if (missed > 0) Action(Sub, $"Read what I missed ({missed})", true, reader.ReadMissed);
        var card = Card(Sub);
        foreach (var h in reader.Recent)
        {
            var a = h.What;
            var text = a.Hidden ? "A code" : a.Text;
            var lines = new StackPanel();
            lines.Children.Add(Small(string.Join(" · ", new[] { a.App, a.Chat }.Where(s => s.Length > 0).Distinct())));
            lines.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 58, Margin = new Thickness(0, 2, 0, 2) });
            lines.Children.Add(Small($"{h.Time:t} · " + (h.Why == null ? "Read aloud" : "Not read, because " + h.Why)));
            AddRow(card, $"{a.App} {a.Chat} {text}", lines, () => reader.ReadAgain(a));
        }
        Action(Sub, "Clear this list", false, reader.Forget);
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

    void BuildChoices(string? open = null)
    {
        Sub.Children.Clear();
        Toggle(Card(Sub), "Read every app",
            settings.Apps.Default ? "Switch off the apps you do not want." : "Only the apps you switch on are read.",
            settings.Apps.Default, v => { settings.Apps.Default = v; BuildChoices(); });
        if (settings.Seen.Count == 0)
        {
            Note(Sub, "No apps yet. An app appears here after its first notification.").Margin = new Thickness(4, 16, 4, 0);
            return;
        }
        Sub.Children.Add(new TextBlock { Text = "Sent you notifications", Style = (Style)FindResource("Heading") });
        foreach (var app in settings.Seen.Keys.OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase))
        {
            var card = Card(Sub);
            ((Border)card.Parent).Margin = new Thickness(0, 0, 0, 8);
            var chats = new StackPanel { Visibility = app == open ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(16, 0, 0, 0) };
            Button more = null!;
            Toggle(card, app, null, settings.Apps.IsOn(app), v =>
            {
                settings.Apps.Set(app, v);
                more.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
                if (!v) chats.Visibility = Visibility.Collapsed;
            });
            more = Action(card, app == open ? "Hide chats" : "Choose chats", false, () =>
            {
                var show = chats.Visibility != Visibility.Visible;
                chats.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                more.Content = Words(show ? "Hide chats" : "Choose chats");
                AutomationProperties.SetName(more, $"{(show ? "Hide" : "Choose")} chats in {app}");
            });
            AutomationProperties.SetName(more, $"{(app == open ? "Hide" : "Choose")} chats in {app}");
            more.HorizontalAlignment = HorizontalAlignment.Left;
            more.Visibility = settings.Apps.IsOn(app) ? Visibility.Visible : Visibility.Collapsed;
            BuildChats(chats, app);
            card.Children.Add(chats);
        }
    }

    void BuildChats(StackPanel panel, string app)
    {
        var rule = settings.ChatRule(app);
        Toggle(panel, "Read every chat",
            rule.Default ? "Switch off the chats you do not want. New chats are read." : "Only the chats you switch on are read.",
            rule.Default, v => { rule.Default = v; BuildChoices(app); });
        if (settings.Seen[app].Count == 0)
        {
            Note(panel, "No chats yet. A chat appears here after its next notification.");
            return;
        }
        Note(panel, "Give important chats a star. They are read even in quiet times.");
        foreach (var chat in settings.Seen[app])
        {
            var row = new DockPanel();
            var star = new ToggleButton { IsChecked = settings.IsImportant(app, chat), Style = (Style)FindResource("Star") };
            AutomationProperties.SetName(star, $"{chat} is important");
            row.Children.Add(star);
            var read = Toggle(row, chat, null, rule.IsOn(chat), v => { rule.Set(chat, v); if (!v) star.IsChecked = false; });
            void Mark(bool important)
            {
                settings.SetImportant(app, chat, important);
                if (important) read.IsChecked = true;
                settings.Save();
            }
            star.Checked += (_, _) => Mark(true);
            star.Unchecked += (_, _) => Mark(false);
            panel.Children.Add(row);
        }
    }

    void BuildWhatYouHear()
    {
        var what = Card(Sub);
        Toggle(what, "Say only who it is from", "Not the message itself.", settings.NameOnly, v => settings.NameOnly = v);
        Toggle(what, "Keep it short", "Long messages are cut. Many messages from one chat become one sentence.", settings.Short, v => settings.Short = v);
        Toggle(what, "Leave out emojis", null, settings.NoEmoji, v => settings.NoEmoji = v);
        Toggle(what, "Hide OTPs and codes", "You hear who sent it, but not the code.", settings.Otp, v => settings.Otp = v);
        Toggle(what, "Remind me of important messages", "You hear them once more if they are still in the notification centre after 5 minutes.", settings.Remind, v => settings.Remind = v);

        var words = Card(Sub, "Your words");
        Field(words, "Words to listen for", "A message with one of these words is read even in quiet times, and even from a chat you switched off. Put commas between the words.", settings.Words, v => settings.Words = v);
        Field(words, "Words to skip", "A message with one of these words is not read. For example: sale, offer", settings.Skip, v => settings.Skip = v);
        Field(words, "Say it another way", "Short forms in chats, and names. One on each line.", settings.SayAs, v => settings.SayAs = v, lines: 6);
    }

    void BuildQuietTimes()
    {
        var quiet = Card(Sub);
        Toggle(quiet, "Only with headphones or Bluetooth", null, settings.Headphones, v => settings.Headphones = v);
        Toggle(quiet, "Obey Do not disturb", "Windows also turns it on for full-screen films, games and presentations.", settings.QuietDnd, v => settings.QuietDnd = v);
        Toggle(quiet, "Stay quiet while the laptop is locked", null, settings.QuietLocked, v => settings.QuietLocked = v);
        Toggle(quiet, "Stay quiet while the microphone is in use", "Keeps your messages out of calls.", settings.QuietMic, v => settings.QuietMic = v);
        Toggle(quiet, "Stay quiet while I am using the laptop", "It reads again after a minute without the keyboard and the mouse.", settings.QuietUsing, v => settings.QuietUsing = v);
        Toggle(quiet, "Quiet hours", null, settings.Quiet, v => settings.Quiet = v);
        Pair(quiet,
            Time("From", settings.QuietStart, v => settings.QuietStart = v),
            Time("Until", settings.QuietEnd, v => settings.QuietEnd = v));
        Note(Sub, "Important chats and messages with one of your words are read even in quiet times, but not while the laptop is locked or the microphone is in use. Give a chat its star under Apps and chats.").Margin = new Thickness(4, 12, 4, 0);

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
        Action(voice, "Test voice", true, () =>
        {
            speaker.Stop();
            speaker.Say(new Announcement("WhatsApp", "Family", "Ravi", "This is how your messages will sound.") { Asked = true }, settings);
        });

        var keys = Card(Sub, "Shortcut keys, in every program");
        Note(keys, "Ctrl + Alt + S stops the voice while it is talking.");
        Toggle(keys, "Ctrl + Alt + R reads my notifications now", "Leave this off if another program uses these keys.", settings.ReadKey, v => settings.ReadKey = v);
    }

    void BuildPhoneAndLaptop()
    {
        var both = Card(Sub);
        Toggle(both, "My phone reads chat apps", "Turn this on while WhatsApp, Telegram and similar apps are read by your phone, so nothing is read twice.", settings.LeaveChats, v => settings.LeaveChats = v);
        Note(both, "Copy your choices to the phone app, or bring them from it.");
        Pair(both, Button("Save settings", false, SaveFile), Button("Load settings", false, LoadFile));
    }

    void BuildStart()
    {
        Toggle(Card(Sub), "Start with Windows", "It waits near the clock, without opening this window.", Program.StartsWithWindows, v => Program.StartsWithWindows = v);
        var updates = Card(Sub, "New versions");
        Note(updates, $"You have version {GetType().Assembly.GetName().Version.ToString(3)}.");
        Action(updates, "Look for updates", false, () => Browse("https://github.com/DeepakJaggupalli/notification-reader/releases/latest"));
        Note(updates, "This opens your browser. The app itself never uses the internet.");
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
        var box = new TextBox { Text = value, AcceptsReturn = lines > 1, MinLines = lines, MaxLines = 10, Style = (Style)FindResource("Field") };
        AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) => { change(box.Text.Replace("\r\n", "\n")); settings.Save(); };
        parent.Children.Add(box);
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
