using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NotificationReader;

/// <summary>One notification, ready to be spoken.</summary>
public sealed record Announcement(
    string App, string Chat, string Sender, string Text, bool NameOnly = false, bool Hidden = false)
{
    /// <summary>Messages of one chat belong together. Other notifications do not.</summary>
    public bool IsChat { get; init; }
    /// <summary>The user asked for this one, so it is read in full even when messages are kept short.</summary>
    public bool Asked { get; init; }
    /// <summary>Goes before everything else that waits.</summary>
    public bool Important { get; init; }
}

/// <summary>How the user wants things to be said. Say holds words that are said in another way.</summary>
public sealed record SpeechStyle(bool Short = false, bool Emojis = true, IReadOnlyDictionary<string, string>? Say = null);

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
    const string Emoji = "(?:[\uD83C-\uD83E][\uDC00-\uDFFF]|[\u2600-\u27BF\u2B00-\u2BFF])";
    const string WordStart = @"(?<![\p{L}\p{N}])", WordEnd = @"(?![\p{L}\p{N}])";
    const int Limit = 1000, ShortLimit = 160;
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
    static readonly Regex SentenceEnd = new("[.!?।](?= )");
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
        ["teams.cloud.microsoft"] = "Microsoft Teams", ["teams.live.com"] = "Microsoft Teams", ["outlook.cloud.microsoft"] = "Outlook",
        ["app.slack.com"] = "Slack", ["discord.com"] = "Discord", ["instagram.com"] = "Instagram",
        ["messenger.com"] = "Messenger", ["facebook.com"] = "Facebook", ["messages.google.com"] = "Messages",
        ["outlook.live.com"] = "Outlook", ["outlook.office.com"] = "Outlook", ["youtube.com"] = "YouTube",
    };

    /// <summary>Short forms from chats that a voice would spell letter by letter. The user can change this list.</summary>
    public static readonly string ShortForms = string.Join("\n",
        "abt = about", "b4 = before", "bcoz = because", "bcz = because", "brb = be right back", "btw = by the way", "cuz = because",
        "gm = good morning", "gn = good night", "gr8 = great", "hbd = happy birthday", "idk = I don't know", "lmk = let me know",
        "msg = message", "nvm = never mind", "omw = on my way", "pls = please", "plz = please", "ppl = people", "sry = sorry",
        "thx = thanks", "tmrw = tomorrow", "ttyl = talk to you later", "ty = thank you", "wbu = what about you", "wyd = what are you doing");

    /// <summary>Characters that only steer the direction of a text. Joiners stay, because emojis need them.</summary>
    static readonly Regex Invisible = new("[\u200B\u200E\u200F\u202A-\u202E\u2060-\u2069\uFEFF]");
    static readonly Regex GroupMessage = new("^(?<sign>~\\s*)?(?<who>[^:\n]{1,60}?)(?<sign>\u200E)?:(\\s+(?<text>.*))?$", RegexOptions.Singleline);

    /// <summary>
    /// In a group, the sender goes before the message: "Ravi: hello". WhatsApp for Windows adds a "~" or an invisible mark
    /// to the name. Without those, "Note: buy milk" stays as it is, unless this is known to be a group.
    /// </summary>
    public static (string Sender, string Text) FromGroup(string text, bool isGroup = false)
    {
        var m = GroupMessage.Match(text);
        return m.Success && (isGroup || m.Groups["sign"].Success) ? (Plain(m.Groups["who"].Value), Plain(m.Groups["text"].Value)) : ("", Plain(text));
    }

    /// <summary>Without invisible characters.</summary>
    public static string Plain(string text) => Invisible.Replace(text, "").Trim();

    static bool HasCode(string text) => BareCode.IsMatch(text) || (CodeWord.IsMatch(text) && Digits.IsMatch(text));

    /// <summary>True when the notification carries an OTP or similar code. A chat's name is not part of the message.</summary>
    public static bool HidesCode(string title, string text, bool isChat) =>
        HasCode(text) || (!isChat && (HasCode(title) || (CodeWord.IsMatch(title) && Digits.IsMatch(text))));

    /// <summary>Minutes since midnight. The range may cross midnight.</summary>
    public static bool InQuietHours(int now, int start, int end) =>
        start != end && (start < end ? now >= start && now < end : now >= start || now < end);

    /// <summary>"Family (3 messages)" becomes "Family".</summary>
    public static string ChatName(string raw) => Counter.Replace(raw, "").Trim();

    /// <summary>The words someone typed, separated by commas.</summary>
    public static List<string> Words(string typed) =>
        typed.Split(',', ';', '\n').Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();

    static string AnyOf(IEnumerable<string> words) => "(" + string.Join("|", words.OrderByDescending(w => w.Length).Select(Regex.Escape)) + ")";

    /// <summary>True when the text has one of the words, as a whole word.</summary>
    public static bool HasWord(string text, IReadOnlyCollection<string> words) =>
        words.Count > 0 && Regex.IsMatch(text, WordStart + AnyOf(words) + WordEnd, NoCase);

    /// <summary>Lines such as "brb = be right back".</summary>
    public static Dictionary<string, string> SayAs(string typed)
    {
        var say = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parts in typed.Split('\n').Select(line => line.Split(new[] { '=' }, 2)))
            if (parts.Length == 2 && parts[0].Trim() is { Length: > 0 } word) say[word] = parts[1].Trim();
        return say;
    }

    /// <summary>Says the words of the list in the other way. "500 gm" is a weight and "GM" can be a name, so those stay.</summary>
    static string ReplaceWords(string text, IReadOnlyDictionary<string, string>? say)
    {
        if (say == null || say.Count == 0) return text;
        string Other(string word) =>
            word.Length < 3 && word == word.ToUpperInvariant() ? word : say.TryGetValue(word, out var other) ? other : word;
        return Regex.Replace(text, WordStart + "(?<![0-9] )" + AnyOf(say.Keys) + WordEnd, m => Other(m.Value), NoCase);
    }

    /// <param name="keepShort">Only the start of a long text.</param>
    /// <param name="emojis">False leaves them out.</param>
    public static string CleanText(string text, bool keepShort = false, bool emojis = true)
    {
        var plain = Marks.Replace(Url.Replace(text, "link"), "");
        var t = Space.Replace(emojis ? SameEmoji.Replace(plain, "$1") : EmojiRun.Replace(plain, " "), " ").Trim();
        if (t.Length == 0) return emojis ? text.Trim() : "an emoji";
        var limit = keepShort ? ShortLimit : Limit;
        if (t.Length <= limit) return t;
        var end = keepShort ? SentenceEnd.Matches(t.Substring(0, limit + 1)).Cast<Match>().Select(m => m.Index).LastOrDefault() : 0;
        var space = t.LastIndexOf(' ', limit);
        return t.Substring(0, end >= limit / 3 ? end : space > limit / 2 ? space : limit) + ", and more";
    }

    /// <summary>Names are read without decoration, unless decoration is all there is.</summary>
    static string CleanName(string name)
    {
        var n = name.Trim();
        if (n.StartsWith("~", StringComparison.Ordinal)) n = n.Substring(1).Trim();
        var plain = Space.Replace(EmojiRun.Replace(n, "").Replace("\uFE0F", ""), " ").Trim();
        return plain.Length > 0 ? plain : n;
    }

    /// <summary>
    /// The words to speak. canSpeak says whether the device has a voice for a language.
    /// before is what was spoken just now: the same chat is not named again, nor the same person.
    /// </summary>
    public static string Sentence(Announcement a, Func<string, bool> canSpeak, Announcement? before = null, SpeechStyle? style = null)
    {
        SpeechStyle how = style ?? new SpeechStyle();
        bool Readable(string s) => Language(s) is not { } tag || canSpeak(tag);
        string Usable(string s) => Readable(s) && !(a.Hidden && Digits.IsMatch(s)) ? s : "";
        string Name(string s)
        {
            var name = CleanName(s);
            return how.Say != null && how.Say.TryGetValue(name, out var other) ? other : name;
        }
        var app = Name(a.App) is { Length: > 0 } known ? known : "Notification";
        var chat = Usable(Name(a.Chat));
        if (string.Equals(chat, app, StringComparison.OrdinalIgnoreCase)) chat = "";
        var who = Usable(Name(a.Sender));
        if (who == chat) who = "";
        var from = (who, chat) switch
        {
            ("", "") => app,
            ("", _) => $"{app}, {chat}",
            (_, "") => $"{app}, {who}",
            _ => $"{app}, {who} in {chat}",
        };
        var sameChat = a.IsChat && before != null && before.App == a.App && before.Chat == a.Chat;
        var lead = sameChat && before!.Sender == a.Sender ? "" : sameChat && who.Length > 0 ? $"{who}: " : $"{from}: ";
        if (a.Hidden) return lead + "a code, not read aloud";
        if (a.NameOnly || string.IsNullOrWhiteSpace(a.Text)) return from;
        if (!Readable(a.Text)) return $"{lead}message in {LanguageName(Language(a.Text))}";
        return lead + CleanText(a.IsChat ? ReplaceWords(a.Text, how.Say) : a.Text, how.Short && !a.Asked, how.Emojis);
    }

    /// <summary>Takes the next one to speak. With keepShort, many waiting messages of one chat become one sentence.</summary>
    public static Announcement Next(List<Announcement> queue, bool keepShort)
    {
        var a = queue[0];
        queue.RemoveAt(0);
        bool Same(Announcement b) => b.IsChat && !b.Asked && b.App == a.App && b.Chat == a.Chat;
        if (!keepShort || !Same(a) || queue.Count(Same) < 3) return a;
        return a with { Sender = "", Text = $"{queue.RemoveAll(Same) + 1} messages", NameOnly = false, Hidden = false };
    }

    /// <summary>What was missed, counted by app: one name for each notification.</summary>
    public static string Missed(IReadOnlyCollection<string> apps)
    {
        var counts = apps.GroupBy(a => a).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} from {g.Key}").ToList();
        if (counts.Count == 1) return $"You missed {apps.Count} notifications from {apps.First()}";
        if (counts.Count > 4) counts = counts.Take(3).Append("some from other apps").ToList();
        return $"You missed {apps.Count} notifications: {string.Join(", ", counts.Take(counts.Count - 1))} and {counts[counts.Count - 1]}";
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
