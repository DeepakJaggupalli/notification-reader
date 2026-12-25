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
    TextBlock status = null!, last = null!;
    Button fix = null!;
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
        speaker.Failed += message => Dispatcher.BeginInvoke(new Action(() => { voiceProblem = message; Refresh(); }));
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
        fix = Action(top, "Open Windows settings", true, () => Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true }));
        Pair(top,
            Button("Read my notifications now", true, async () =>
            {
                var count = await reader.ReadDrawer();
                if (count == 0) { last.Text = "Nothing to read right now."; last.Visibility = Visibility.Visible; }
            }),
            Button("Stop talking", false, speaker.Stop), first: 1.6);
        Action(top, "Choose apps and chats", false, ShowChoices);

        var privacy = Card(Main, "Privacy");
        Toggle(privacy, "Hide OTPs and codes", "You hear who sent it, but not the code.", settings.Otp, v => settings.Otp = v);
        Toggle(privacy, "Only with headphones or Bluetooth", null, settings.Headphones, v => settings.Headphones = v);
        Toggle(privacy, "Say only who it is from", null, settings.NameOnly, v => settings.NameOnly = v);

        var quiet = Card(Main, "Quiet times");
        Toggle(quiet, "Obey Do not disturb", "Windows also turns it on for full-screen films, games and presentations.", settings.QuietDnd, v => settings.QuietDnd = v);
        Toggle(quiet, "Stay quiet while the laptop is locked", null, settings.QuietLocked, v => settings.QuietLocked = v);
        Toggle(quiet, "Stay quiet while the microphone is in use", "Keeps your messages out of calls.", settings.QuietMic, v => settings.QuietMic = v);
        Toggle(quiet, "Quiet hours", null, settings.Quiet, v => settings.Quiet = v);
        Pair(quiet,
            Time("From", settings.QuietStart, v => settings.QuietStart = v),
            Time("Until", settings.QuietEnd, v => settings.QuietEnd = v));

        var voice = Card(Main, "Voice");
        var voices = new List<(string Name, string Id)> { ("Automatic voice", "") };
        voices.AddRange(Speaker.Voices().Select(v => ($"{v.DisplayName} ({LanguageOf(v.Language)})", v.Id)));
        voice.Children.Add(Pick("Voice", voices, settings.Voice, v => settings.Voice = v));
        var speed = Note(voice, $"Speed: {settings.Speed}%");
        var slider = new Slider { Minimum = 50, Maximum = 200, Value = settings.Speed, TickFrequency = 5, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 25, Margin = new Thickness(0, 4, 0, 8) };
        AutomationProperties.SetName(slider, "Speech speed");
        slider.ValueChanged += (_, e) => { settings.Speed = (int)e.NewValue; speed.Text = $"Speed: {settings.Speed}%"; settings.Save(); };
        voice.Children.Add(slider);
        Action(voice, "Test voice", false, () =>
        {
            voiceProblem = null;
            Refresh();
            speaker.Say(new Announcement("WhatsApp", "Family", "Ravi", "This is how your messages will sound."), settings);
        });

        var both = Card(Main, "Phone and laptop");
        Toggle(both, "My phone reads chat apps", "Turn this on while WhatsApp, Telegram and similar apps are read by your phone, so nothing is read twice.", settings.LeaveChats, v => settings.LeaveChats = v);
        Note(both, "Copy your choices to the phone app, or bring them from it.");
        Pair(both, Button("Save settings", false, SaveFile), Button("Load settings", false, LoadFile));

        var start = Card(Main, "This laptop");
        Toggle(start, "Start with Windows", "It waits near the clock, without opening this window.", Program.StartsWithWindows, v => Program.StartsWithWindows = v);

        Note(Main, "Your messages stay on this laptop. This app never uses the internet.").Margin = new Thickness(4, 20, 4, 0);
        Refresh();
    }

    void Refresh()
    {
        enabled.IsChecked = settings.Enabled;
        status.Text = reader.Problem ?? voiceProblem
            ?? (!settings.Enabled ? "Reading is switched off."
            : !settings.Apps.Default ? "Reading only the apps you chose."
            : "Reading every notification that arrives on this laptop.");
        last.Text = "Last notification: " + reader.Last;
        last.Visibility = reader.Last.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        fix.Visibility = reader.Problem != null ? Visibility.Visible : Visibility.Collapsed;
    }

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
        BuildMain();
        Say("Settings loaded.");
    }

    void Say(string message) => MessageBox.Show(this, message, Title);

    // ---- apps and chats page

    internal void ShowChoices()
    {
        BuildChoices();
        MainPage.Visibility = Visibility.Collapsed;
        ChoicePage.Visibility = Visibility.Visible;
    }

    void Back(object sender, RoutedEventArgs e)
    {
        ChoicePage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        Refresh();
    }

    void BuildChoices(string? open = null)
    {
        Choices.Children.Clear();
        Toggle(Card(Choices), "Read every app",
            settings.Apps.Default ? "Switch off the apps you do not want." : "Only the apps you switch on are read.",
            settings.Apps.Default, v => { settings.Apps.Default = v; BuildChoices(); });
        if (settings.Seen.Count == 0)
        {
            Note(Choices, "No apps yet. An app appears here after its first notification.").Margin = new Thickness(4, 16, 4, 0);
            return;
        }
        Choices.Children.Add(new TextBlock { Text = "Sent you notifications", Style = (Style)FindResource("Heading") });
        foreach (var app in settings.Seen.Keys.OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase))
        {
            var card = Card(Choices);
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
        foreach (var chat in settings.Seen[app]) Toggle(panel, chat, null, rule.IsOn(chat), v => rule.Set(chat, v));
        if (settings.Seen[app].Count == 0) Note(panel, "No chats yet. A chat appears here after its next notification.");
    }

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

    TextBlock Note(Panel parent, string text)
    {
        var t = new TextBlock { Text = text, Style = (Style)FindResource("Note"), Margin = new Thickness(0, 4, 0, 6) };
        parent.Children.Add(t);
        return t;
    }

    Button Button(string label, bool primary, Action click)
    {
        var b = new Button { Content = Words(label), Style = (Style)FindResource(primary ? "Primary" : "Secondary") };
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click();
        return b;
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
