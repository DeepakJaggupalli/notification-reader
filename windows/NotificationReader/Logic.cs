using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <summary>How many messages this one stands for.</summary>
    public int Count { get; init; } = 1;
    /// <summary>Set when this is said once more because nobody has opened it. It is the number that Windows gave the notification.</summary>
    public uint? Reminder { get; init; }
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

    // ---- codes and passwords

    const string Secret = "(?:otps?|codes?|passcodes?|passwords?|pwd|[mtu]?-?pins?)";
    /// <summary>A code of letters with digits (K3P-9XQ) or of capital letters (ABC-XYZ).</summary>
    const string Mixed = @"(?:(?=[^\s0-9]*[0-9])(?=\S*[A-Za-z])[^\s.]{4,}|(?-i:[A-Z]{3,5}-[A-Z]{3,5})(?![A-Za-z0-9]))";
    const string Pairs = "[0-9]{2}(?:[ -][0-9]{2}){2,3}(?![0-9])", NoYear = "(?<![0-9])(?!(?:19|20)[0-9]{2}(?![0-9]))[0-9]{4,8}(?![0-9])";

    /// <summary>With one of these words, any number of 4 to 8 digits is taken for a code.</summary>
    static readonly Regex CodeWord = new(
        "(?<![A-Za-z])(" + Secret + "|cvv|c[oó]digos?|(?:login|access|security|sign-?in) tokens?)(?![A-Za-z])" +
        // Not as a part of names such as विपिन, कोझिकोड and कोडाइकनाल.
        @"|(?<![\p{L}\p{M}])(?:ओटीपी|पासवर्ड|(?:पास|एम|टी|एटीएम)?(?:कोड|पिन)(?:चा|ची|चे|च्या|ला|ने|साठी)?(?![\p{L}\p{M}])|ఓటీపీ|ఓటిపి|కోడ్|పాస్కోడ్|ஓடிபி|ಒಟಿಪಿ|ಕೋಡ್|ಪಾಸ್ಕೋಡ್|ഒടിപി|ওটিপি|ઓટીપી|ਓਟੀਪੀ)", NoCase);
    /// <summary>The year in "Code Club 2024", but not the number in "Login code 2024".</summary>
    static readonly Regex YearInName = new(@"(?<!(?<![A-Za-z])(?:code|otp|pin|password|passcode)[\s:.-]{1,3})(?<![0-9])(?:19|20)[0-9]{2}(?![0-9])", NoCase);
    static readonly Regex Digits = new("(?<![0-9])([0-9]{4,8}|[0-9]{3}[- ][0-9]{3,4}|[0-9](?:[ -][0-9]){3,7})(?![0-9])");
    /// <summary>Nothing but six digits, or "its 482910". An amount such as 150000/- is not a code.</summary>
    static readonly Regex BareCode = new(@"^[^\p{L}\p{N}₹$€£]*(?:(?:it'?s|here(?: it is)?)[^\p{L}\p{N}₹$€£]+)?[0-9]{3}[- ]?[0-9]{3}[^\p{L}\p{N}₹$€£/]*$", NoCase);
    /// <summary>What Android 15 and newer write in the place of a message that looks like a code.</summary>
    static readonly Regex Withheld = new(@"^\W*sensitive notification content hidden\W*$", NoCase);
    static readonly Regex[] Telling = new[]
    {
        // the password is Tata@2024, code: K3P-9XQ, the code for the gate is A482
        "(?<![A-Za-z])" + Secret + @"(?:\s+(?:for|to)\s[^.:\n]{1,40}?)?(?:\s+(?:is|are)\b[\s:]*|\s*[:=]\s*)[('\[]?(?!https?:|www\.)(?:" + Mixed + "|" + Pairs + "|[0-9]{4,12}(?![0-9]))",
        // K3P-9XQ is your Slack code, 4829 is your code
        @"(?<!\S)(?:" + Mixed + @"|[0-9]{4,8})\s+is\s+(?:your|my|the)\s[^.\n]{0,40}?" + Secret + "(?![A-Za-z])",
        // the code WDJB-MJHT, login code (K3P-9XQ), otp 48 29 10
        @"(?<![A-Za-z])(?:otp|codes?|passcode)[\s:.]{1,3}[('\[]?(?:" + Pairs + "|(?-i:[A-Z0-9]{3,5}-[A-Z0-9]{3,5})(?![A-Za-z0-9]))",
        // cvv 482
        "(?<![A-Za-z])cvv[^0-9]{0,12}[0-9]{3,4}(?![0-9])",
        // enter 482910
        @"(?<![A-Za-z])(?:use|enter|type)\s+[0-9]{6}(?![0-9])\s*(?:$|[.,!])",
        // verification: 482910. Spaces belong to one part only, or a long row of them would take minutes.
        @"(?<![A-Za-z])verification(?:\s*(?:number|id|no\.?))?(?:\s*[:=])?\s*" + NoYear,
        // 482910 to verify your login
        NoYear + @"\s+to\s+(?:verify|log\s?in|sign\s?in|authenticate|confirm\s+(?:your|the)\s+(?:e-?mail|log\s?in|sign|identity|account))(?![A-Za-z])",
    }.Select(p => new Regex(p, NoCase)).ToArray();
    /// <summary>password: sunrise, the password is: sunrise</summary>
    static readonly Regex PasswordWord = new(@"(?<![A-Za-z])(?:passcode|password|pwd)(?:\s+is)?\s*[:=]\s*(?!https?:|www\.)\S{4,}\s*(?:$|[.,;])", NoCase);
    static readonly Regex MixedCode = new(@"(?<!\S)" + Mixed, NoCase);

    static readonly Regex Url = new(@"(https?://|www\.)\S+", NoCase);
    static readonly Regex Counter = new(@"\s*\([0-9]+ (?:(?:new |unread )?messages?|[^\x00-\x7F][^)]*)\)\s*$", NoCase);
    static readonly Regex Maker = new(@"\b(?:microsoft|google|facebook|business|desktop|x)\b", NoCase);
    static readonly Regex AboutItself = new(@"^(?:[0-9]+ (?:new |unread )?messages?(?: from [0-9]+ (?:chats?|conversations?|contacts?))?|checking for (?:new )?messages\W*)$", NoCase);
    static readonly Regex Marks = new(@"(?<![\p{L}\p{N}_*~])[*_~]+(?=\S)|(?<=\S)[*_~]+(?![\p{L}\p{N}_*~])");
    static readonly Regex SameEmoji = new("(" + Emoji + "\uFE0F?)\\1+");
    static readonly Regex OtherScript = new("[\u0600-\u06FF\u0900-\u0D7F]+(?:[\\s\u200C\u200D]+[\u0600-\u06FF\u0900-\u0D7F]+)*");
    static readonly Regex EmojiRun = new(Emoji + "(?:" + Emoji + "|\uFE0F|\u200D)*");
    static readonly Regex Space = new(@"\s+");
    static readonly Regex SentenceEnd = new("[.!?।](?= )");

    static readonly HashSet<string> ChatApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "whatsapp", "whatsapp business", "telegram", "telegram desktop", "telegram x", "signal", "messenger",
        "facebook messenger", "instagram", "discord", "slack", "microsoft teams", "teams", "skype", "google chat",
        "chat", "snapchat", "messages", "google messages", "phone link", "viber", "line", "wechat", "arattai",
    };

    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "google chrome", "microsoft edge", "firefox", "mozilla firefox", "brave", "opera", "opera browser", "vivaldi", "chromium" };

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

    /// <summary>Android writes the group and the sender above a message: "Family: Ravi", or "Family (3 messages): Ravi".</summary>
    public static (string Chat, string Sender) FromTitle(string title)
    {
        var at = title.LastIndexOf(": ", StringComparison.Ordinal);
        return at > 0 ? (ChatName(title.Substring(0, at)), title.Substring(at + 2).Trim()) : (ChatName(title), "");
    }

    /// <summary>What a chat app on the phone says about itself, such as "5 messages from 3 chats". The messages come by themselves.</summary>
    public static bool IsNoMessage(string app, string title, string text) =>
        (title.Length == 0 || title.Equals(app, StringComparison.OrdinalIgnoreCase)) && AboutItself.IsMatch(text);

    /// <summary>"WhatsApp" on the laptop and "WhatsApp Business" on the phone can bring the same chats, but Teams does not bring those of WhatsApp.</summary>
    static bool SameChats(string app, string other)
    {
        static string Kind(string s) => Maker.Replace(s, "").Trim();
        bool Known(string s) => IsChatApp(s) && s != PhoneApps.Link;
        return !Known(app) || !Known(other) || Kind(app).Equals(Kind(other), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The same message, once from an app on the laptop and once from the phone. Signs and spaces can differ, a long text can be cut,
    /// and the names can stand in another order: "Ravi in Family" or "Family: Ravi".
    /// </summary>
    public static bool IsSameMessage(Announcement a, Announcement b)
    {
        // Telugu and Hindi write their vowels as marks. The mark after an emoji is no letter.
        static bool IsMark(char c) => c != '\uFE0F' && char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
        static string Letters(string s) => new(s.Where(c => char.IsLetterOrDigit(c) || IsMark(c)).ToArray());
        static bool Has(string s, string part) => s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        if (!SameChats(a.App, b.App)) return false;
        string x = Letters(a.Chat + a.Sender + a.Text), y = Letters(b.Chat + b.Sender + b.Text), p = Letters(a.Text), q = Letters(b.Text), who = Letters(a.Sender), other = Letters(b.Sender);
        if (p.Length == 0 || q.Length == 0) return x == y && a.Text.Trim() == b.Text.Trim(); // only emojis
        if ((x.Length == y.Length || Math.Min(p.Length, q.Length) >= 30) && string.Compare(x, 0, y, 0, Math.Min(x.Length, y.Length), StringComparison.OrdinalIgnoreCase) == 0) return true;
        // Two people in one group: both write "Happy birthday Sita".
        if (who.Length > 0 && other.Length > 0 && !Has(who, other) && !Has(other, who)) return false;
        // For a sentence, one name in common is enough. "ok" can be from anybody.
        bool Common(string name) => name.Length > 0 && Has(x, name) && Has(y, name);
        return Math.Min(p.Length, q.Length) >= 12 && x.EndsWith(q, StringComparison.OrdinalIgnoreCase) && y.EndsWith(p, StringComparison.OrdinalIgnoreCase)
            && new[] { a.Chat, a.Sender, b.Chat, b.Sender }.Any(name => Common(Letters(name)));
    }

    /// <summary>Without invisible characters.</summary>
    public static string Plain(string text) => Invisible.Replace(text, "").Trim();

    static bool Tells(string text) => PasswordWord.IsMatch(text) || Telling.Any(t => t.IsMatch(text));
    static bool HasCode(string text) => BareCode.IsMatch(text) || Withheld.IsMatch(text) || (CodeWord.IsMatch(text) && Digits.IsMatch(text)) || Tells(text);
    /// <summary>A phone number is longer.</summary>
    static bool HasShortNumber(string name) => Digits.IsMatch(name) && name.Count(char.IsDigit) <= 8;
    /// <summary>"4829", but not "Flat 4829" or a phone number.</summary>
    static bool IsShortNumber(string title) => HasShortNumber(title) && !title.Any(char.IsLetter);

    /// <summary>True when the notification carries a code or a password. A chat's name is not part of the message.</summary>
    public static bool HidesCode(string title, string text, bool isChat) =>
        HasCode(text) || (!isChat && (HasCode(title) || Tells(title + " " + text)
            || (CodeWord.IsMatch(title) && Digits.IsMatch(text)) || (CodeWord.IsMatch(text) && IsShortNumber(title))));

    static bool HoldsCode(string name) => HasCode(name) || Digits.IsMatch(name) || MixedCode.IsMatch(name);

    /// <summary>True when the title itself holds the code, so it must not be shown or kept either.</summary>
    public static bool CodeInTitle(string title, string text) => HoldsCode(title) && HidesCode(title, text, isChat: false);

    /// <summary>
    /// Chat apps also send notifications that are no chats, such as "Your login code" above "4829", or "Login code: 4829". True when the title is such a one and no name.
    /// </summary>
    public static bool CodeWithTitle(string title, string text)
    {
        // Somebody in a group, whatever the group is called: "Code review: Ravi", "Pin code 500081: Ravi". There the message is judged alone.
        var who = FromTitle(title).Sender;
        if (who.Length > 0 && !CodeWord.IsMatch(who) && !HasShortNumber(who) && !Telling.Any(t => t.IsMatch(title))) return false;
        // A company can send an SMS from the number 57575. "4829" above "is your code" is no sender.
        if (IsShortNumber(title)) return !HasCode(text) && Tells(title + " " + text);
        var name = YearInName.Replace(title, "");
        return Tells(title) || HasCode(name) || !HasCode(text) && HidesCode(name, text, isChat: false);
    }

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
        // A voice says nothing at all for "?".
        if (!t.Any(char.IsLetterOrDigit) && !EmojiRun.IsMatch(t)) return t.Contains("?") ? "question mark" : t.Contains("!") ? "exclamation mark" : "only signs";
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
        string Usable(string s) => Readable(s) && !(a.Hidden && HoldsCode(s)) ? s : "";
        string Name(string s)
        {
            var name = CleanName(s);
            if (!Readable(name)) name = OtherScript.Replace(name, " ") is var rest && rest.Any(char.IsLetterOrDigit) ? CleanName(rest) : "";
            return how.Say != null && how.Say.TryGetValue(name, out var other) ? other : name;
        }
        var app = Name(a.App) is { Length: > 0 } known ? known : "Notification";
        var chat = Usable(Name(a.Chat));
        if (string.Equals(chat, app, StringComparison.OrdinalIgnoreCase)) chat = "";
        if (a.Reminder != null) app = "Reminder, " + app;
        var who = Usable(Name(a.Sender));
        if (who == chat) who = "";
        var from = (who, chat) switch
        {
            ("", "") => app,
            ("", _) => $"{app}, {chat}",
            (_, "") => $"{app}, {who}",
            _ => $"{app}, {who} in {chat}",
        };
        var sameChat = a.IsChat && a.Reminder == null && before != null && before.App == a.App && before.Chat == a.Chat;
        var lead = sameChat && before!.Sender == a.Sender ? "" : sameChat && who.Length > 0 ? $"{who}: " : $"{from}: ";
        if (a.Hidden) return lead + "a code, not read aloud";
        if (a.NameOnly || string.IsNullOrWhiteSpace(a.Text)) return from;
        string Clean(string s) => CleanText(a.IsChat ? ReplaceWords(s, how.Say) : s, how.Short && !a.Asked, how.Emojis);
        if (Readable(a.Text)) return lead + Clean(a.Text);
        // One word that no voice can say must not hide the others.
        var other = LanguageName(Language(a.Text));
        var others = OtherScript.Replace(a.Text, " ");
        return lead + (others.Any(char.IsLetter) ? $"{Clean(others).TrimEnd('.', ',', ' ')}, and some {other}" : $"message in {other}");
    }

    /// <summary>Takes the next one to speak. With keepShort, many waiting messages of one chat become one sentence.</summary>
    public static Announcement Next(List<Announcement> queue, bool keepShort)
    {
        var a = queue[0];
        queue.RemoveAt(0);
        bool Same(Announcement b) => b.IsChat && !b.Asked && !b.Important && b.App == a.App && b.Chat == a.Chat;
        if (!keepShort || !Same(a) || queue.Count(Same) < 3) return a;
        var count = a.Count + queue.Where(Same).Sum(b => b.Count);
        queue.RemoveAll(Same);
        return a with { Sender = "", Text = $"{count} messages", Count = count, NameOnly = false, Hidden = false };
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

    public static bool IsBrowser(string app) => Browsers.Contains(app.Trim());

    /// <summary>Apps people often have on both the phone and the laptop.</summary>
    public static bool IsChatApp(string app) => ChatApps.Contains(app.Trim());
}
