using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NotificationReader;

/// <summary>One notification, ready to be spoken.</summary>
public sealed record Announcement(
    string App, string Chat, string Sender, string Text, bool NameOnly = false, bool Hidden = false);

/// <summary>An on/off choice for many names: a default, and a list of exceptions for each default.</summary>
public sealed class Rule
{
    public bool Default = true;
    public readonly SortedSet<string> On = new(StringComparer.Ordinal);
    public readonly SortedSet<string> Off = new(StringComparer.Ordinal);

    public bool IsOn(string name) => Default ? !Off.Contains(name) : On.Contains(name);

    public void Set(string name, bool value)
    {
        var list = Default ? Off : On;
        if (value == Default) list.Remove(name); else list.Add(name);
    }
}

/// <summary>Remembers recent alerts, so the same alert posted again and again is read once.</summary>
public sealed class Repeats(TimeSpan window)
{
    readonly Dictionary<string, DateTime> last = new();

    public bool Seen(string key, DateTime now)
    {
        foreach (var old in last.Where(p => now - p.Value > window).Select(p => p.Key).ToList()) last.Remove(old);
        var seen = last.ContainsKey(key);
        last[key] = now;
        return seen;
    }
}

/// <summary>Plain rules with no Windows code. shared/cases.json lists what they must do.</summary>
public static class Logic
{
    const string Emoji = "(?:[\uD83C-\uD83E][\uDC00-\uDFFF]|[\u2600-\u27BF])";
    const int Limit = 1000;
    const RegexOptions NoCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    static readonly Regex CodeWord = new(
        "(?<![A-Za-z])(otps?|codes?|passcodes?|passwords?|pins?|cvv)(?![A-Za-z])" +
        "|ओटीपी|कोड|ఓటీపీ|ఓటిపి|కోడ్|ஓடிபி|ಒಟಿಪಿ|ಕೋಡ್|ഒടിപി|ওটিপি|ઓટીપી|ਓਟੀਪੀ", NoCase);
    static readonly Regex Digits = new("(?<![0-9])([0-9]{4,8}|[0-9]{3}[- ][0-9]{3,4}|[0-9](?: [0-9]){3,7})(?![0-9])");
    static readonly Regex BareCode = new(@"^\s*[0-9]{3}[- ]?[0-9]{3}\s*$");
    static readonly Regex Url = new(@"(https?://|www\.)\S+", NoCase);
    static readonly Regex Counter = new(@"\s*\([0-9]+ [^)]*\)\s*$");
    static readonly Regex Marks = new(@"(?<![\p{L}\p{N}_*~])[*_~]+(?=\S)|(?<=\S)[*_~]+(?![\p{L}\p{N}_*~])");
    static readonly Regex SameEmoji = new("(" + Emoji + "\uFE0F?)\\1+");
    static readonly Regex EmojiRun = new(Emoji + "(?:" + Emoji + "|\uFE0F|\u200D)*");
    static readonly Regex Space = new(@"\s+");
    static readonly Regex Domain = new(@"^(?:www\.)?((?:[a-z0-9-]+\.)+[a-z]{2,})$", NoCase);

    static readonly HashSet<string> ChatApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "whatsapp", "whatsapp business", "telegram", "telegram desktop", "telegram x", "signal", "messenger",
        "facebook messenger", "instagram", "discord", "slack", "microsoft teams", "teams", "skype", "google chat",
        "chat", "snapchat", "messages", "google messages", "phone link", "viber", "line", "wechat", "arattai",
    };

    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "google chrome", "microsoft edge", "firefox", "mozilla firefox", "brave", "opera", "opera browser", "vivaldi", "chromium" };

    static readonly Dictionary<string, string> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["web.whatsapp.com"] = "WhatsApp", ["web.telegram.org"] = "Telegram", ["mail.google.com"] = "Gmail",
        ["chat.google.com"] = "Google Chat", ["calendar.google.com"] = "Google Calendar", ["teams.microsoft.com"] = "Microsoft Teams",
        ["app.slack.com"] = "Slack", ["discord.com"] = "Discord", ["instagram.com"] = "Instagram",
        ["messenger.com"] = "Messenger", ["facebook.com"] = "Facebook", ["messages.google.com"] = "Messages",
        ["outlook.live.com"] = "Outlook", ["outlook.office.com"] = "Outlook", ["youtube.com"] = "YouTube",
    };

    static bool HasCode(string text) => BareCode.IsMatch(text) || (CodeWord.IsMatch(text) && Digits.IsMatch(text));

    /// <summary>True when the notification carries an OTP or similar code. A chat's name is not part of the message.</summary>
    public static bool HidesCode(string title, string text, bool isChat) =>
        HasCode(text) || (!isChat && (HasCode(title) || (CodeWord.IsMatch(title) && Digits.IsMatch(text))));

    /// <summary>Minutes since midnight. The range may cross midnight.</summary>
    public static bool InQuietHours(int now, int start, int end) =>
        start != end && (start < end ? now >= start && now < end : now >= start || now < end);

    /// <summary>"Family (3 messages)" becomes "Family".</summary>
    public static string ChatName(string raw) => Counter.Replace(raw, "").Trim();

    public static string CleanText(string text)
    {
        var t = Space.Replace(SameEmoji.Replace(Marks.Replace(Url.Replace(text, "link"), ""), "$1"), " ").Trim();
        if (t.Length <= Limit) return t;
        var cut = t.LastIndexOf(' ', Limit);
        return t.Substring(0, cut > Limit / 2 ? cut : Limit) + ", and more";
    }

    /// <summary>Names are read without decoration, unless decoration is all there is.</summary>
    static string CleanName(string name)
    {
        var n = name.Trim();
        if (n.StartsWith("~", StringComparison.Ordinal)) n = n.Substring(1).Trim();
        var plain = Space.Replace(EmojiRun.Replace(n, "").Replace("\uFE0F", ""), " ").Trim();
        return plain.Length > 0 ? plain : n;
    }

    /// <summary>The words to speak. canSpeak says whether the device has a voice for a language.</summary>
    public static string Sentence(Announcement a, Func<string, bool> canSpeak)
    {
        bool Readable(string s) => Language(s) is not { } tag || canSpeak(tag);
        string Usable(string s) => Readable(s) && !(a.Hidden && Digits.IsMatch(s)) ? s : "";
        var app = string.IsNullOrWhiteSpace(a.App) ? "Notification" : a.App;
        var chat = Usable(CleanName(a.Chat));
        if (string.Equals(chat, app, StringComparison.OrdinalIgnoreCase)) chat = "";
        var who = Usable(CleanName(a.Sender));
        if (who == chat) who = "";
        var from = (who, chat) switch
        {
            ("", "") => app,
            ("", _) => $"{app}, {chat}",
            (_, "") => $"{app}, {who}",
            _ => $"{app}, {who} in {chat}",
        };
        if (a.Hidden) return $"{from}: a code, not read aloud";
        if (a.NameOnly || string.IsNullOrWhiteSpace(a.Text)) return from;
        return Readable(a.Text) ? $"{from}: {CleanText(a.Text)}" : $"{from}: message in {LanguageName(Language(a.Text))}";
    }

    /// <summary>Language tag from the script used in the text, or null for the device's default voice.</summary>
    public static string? Language(string text)
    {
        foreach (var c in text)
        {
            var tag = c switch
            {
                >= '\u0900' and <= '\u097F' => "hi-IN",
                >= '\u0980' and <= '\u09FF' => "bn-IN",
                >= '\u0A00' and <= '\u0A7F' => "pa-IN",
                >= '\u0A80' and <= '\u0AFF' => "gu-IN",
                >= '\u0B00' and <= '\u0B7F' => "or-IN",
                >= '\u0B80' and <= '\u0BFF' => "ta-IN",
                >= '\u0C00' and <= '\u0C7F' => "te-IN",
                >= '\u0C80' and <= '\u0CFF' => "kn-IN",
                >= '\u0D00' and <= '\u0D7F' => "ml-IN",
                >= '\u0600' and <= '\u06FF' => "ur-IN",
                _ => null,
            };
            if (tag != null) return tag;
        }
        return null;
    }

    static string LanguageName(string? tag) => tag switch
    {
        "hi-IN" => "Hindi", "bn-IN" => "Bengali", "pa-IN" => "Punjabi", "gu-IN" => "Gujarati", "or-IN" => "Odia",
        "ta-IN" => "Tamil", "te-IN" => "Telugu", "kn-IN" => "Kannada", "ml-IN" => "Malayalam", "ur-IN" => "Urdu",
        _ => "another language",
    };

    /// <summary>Apps people often have on both the phone and the laptop.</summary>
    public static bool IsChatApp(string app) => ChatApps.Contains(app.Trim());

    /// <summary>Browser notifications end with the website. The website is the real app, for example WhatsApp Web.</summary>
    public static (string App, List<string> Texts) Origin(string app, IReadOnlyList<string> texts)
    {
        var all = texts.ToList();
        if (all.Count < 2 || !Browsers.Contains(app.Trim())) return (app, all);
        var m = Domain.Match(all[all.Count - 1].Trim());
        // "report.pdf" looks like a website too, but a download has only a title and a file name.
        if (!m.Success || all.Count < 3) return (app, all);
        var site = m.Groups[1].Value.ToLowerInvariant();
        all.RemoveAt(all.Count - 1);
        return (Sites.TryGetValue(site, out var known) ? known : site, all);
    }
}
