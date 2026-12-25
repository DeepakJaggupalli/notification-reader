using System;
using System.Linq;
using System.Threading;
using NotificationReader;
using Xunit;

/// <summary>What happens to messages that wait for the voice. The voice is silent here, but takes as long as a real one.</summary>
[Collection("One voice at a time")]
public class ReaderTests
{
    static Announcement Message(string chat, string text) => new("WhatsApp", chat, "", text) { IsChat = true };

    static void With(Action<Settings, Speaker, Reader> test)
    {
        var settings = new Settings { QuietMic = false, QuietDnd = false }; // the computer of the test must not decide
        using var speaker = new Speaker(silent: true);
        using var reader = new Reader(settings, speaker);
        test(settings, speaker, reader);
    }

    static void Arrive(Settings settings, Speaker speaker, Reader reader, params string[] texts)
    {
        foreach (var text in texts)
        {
            var a = Message("Ravi", text);
            reader.Add(new Heard(DateTime.Now, a, null, false));
            speaker.Say(a, settings);
        }
    }

    static string[] Missed(Reader reader) => reader.Missed.Select(h => h.What.Text).ToArray();

    [Fact]
    public void WhatWaitedDuringAPauseIsMissedAndCanBeRead() => With((settings, speaker, reader) =>
    {
        var texts = new[] { "are you coming to the office today", "ok", "bring the papers", "ok" };
        Arrive(settings, speaker, reader, texts);
        reader.Pause(DateTime.Now.AddHours(1));
        Assert.Equal(texts, Missed(reader));
        Assert.All(reader.Recent, h => Assert.Equal("you paused it", h.Why));
        Assert.False(speaker.Busy);

        reader.ReadMissed(); // asked for, so the pause does not count
        reader.Quieten();
        Assert.True(speaker.Busy);
        Assert.Empty(reader.Missed);

        reader.Stop(); // the user does not want to hear them now, so they are not offered again
        Assert.Empty(reader.Missed);
        Assert.All(reader.Recent, h => Assert.Equal("you stopped it", h.Why));
    });

    [Fact]
    public void ReadingOneAgainDoesNotLoseTheOthers() => With((settings, speaker, reader) =>
    {
        Arrive(settings, speaker, reader, "are you coming to the office today", "bring the papers");
        reader.ReadAgain(Message("Sita", "an older one that is read in between"));
        reader.Pause(DateTime.Now.AddHours(1));
        Assert.Equal(new[] { "are you coming to the office today", "bring the papers" }, Missed(reader));
    });

    [Fact]
    public void ManyMessagesInOneSentenceAreMissedTogether() => With((settings, speaker, reader) =>
    {
        settings.Short = true;
        var first = new Announcement("WhatsApp", "Sita", "", "are you coming to the office today") { IsChat = true };
        reader.Add(new Heard(DateTime.Now, first, null, false));
        speaker.Say(first, settings);
        Arrive(settings, speaker, reader, "one", "two", "three", "four", "five");
        for (var i = 0; i < 100 && speaker.Last?.Count != 5; i++) Thread.Sleep(100);
        Assert.Equal("5 messages", speaker.Last!.Text);
        reader.Pause(DateTime.Now.AddHours(1));
        Assert.Equal(new[] { "one", "two", "three", "four", "five" }, Missed(reader)); // Sita's was read to the end
    });

    [Fact]
    public void HowManyWereMissedIsToldAgainWhenNobodyHeardIt() => With((settings, speaker, reader) =>
    {
        var missed = new Heard(DateTime.Now, Message("Ravi", "hello"), "the laptop was locked", true) { Told = true };
        reader.Add(missed);
        speaker.Say(new Announcement("Notification Reader", "", "", "You missed 6 notifications from WhatsApp"), settings);
        reader.Pause(DateTime.Now.AddHours(1));
        Assert.False(missed.Told);

        reader.Pause(default);
        missed.Told = true;
        speaker.Say(new Announcement("Notification Reader", "", "", "You missed 6 notifications from WhatsApp"), settings);
        reader.ReadAgain(Message("Sita", "an older one that is read in between"));
        Assert.False(missed.Told);
    });

    [Fact]
    public void NewMessagesAreNotLostWhenTheUserAsksForTheMissedOnes() => With((settings, speaker, reader) =>
    {
        var old = new[] { "old one", "old two", "old three", "old four", "old five" };
        foreach (var text in old) reader.Add(new Heard(DateTime.Now, Message("Ravi", text), "the laptop was locked", true));
        speaker.Say(Message("Ravi", "4 messages") with { Count = 4 }, settings);
        reader.ReadMissed();
        Assert.Equal(old.Append("4 messages"), speaker.Stop().Select(a => a.Text));
    });

    [Fact]
    public void WhatTheUserAsksForIsNotSaidTwice() => With((settings, speaker, reader) =>
    {
        var again = Message("Ravi", "are you coming to the office today");
        speaker.Say(new Announcement("Notification Reader", "", "", "You missed 6 notifications from WhatsApp"), settings);
        speaker.Say(again with { Important = true, Reminder = 7 }, settings);
        speaker.Say(Message("Sita", "4 messages") with { Count = 4 }, settings);
        speaker.Say(Message("Ravi", "bring the papers"), settings);
        reader.ReadAgain(again);
        Assert.Equal(new[] { again.Text, "4 messages", "bring the papers" }, speaker.Stop().Select(a => a.Text));

        // "Once more" while "4 messages" is being said.
        speaker.Say(Message("Sita", "4 messages") with { Count = 4 }, settings);
        for (var i = 0; i < 100 && speaker.Last?.Count != 4; i++) Thread.Sleep(20);
        reader.ReadLast();
        Assert.Equal("4 messages", Assert.Single(speaker.Stop()).Text);
    });

    [Fact]
    public void WhatWasStoppedCanBeReadAgain() => With((settings, speaker, reader) =>
    {
        Arrive(settings, speaker, reader, "are you coming to the office today");
        reader.Stop();
        Assert.Equal("you stopped it", Assert.Single(reader.Recent).Why);
        reader.ReadAgain(reader.Recent[0].What);
        Assert.Null(reader.Recent[0].Why);
    });

    [Fact]
    public void AReminderThatWasCutOffComesLater() => With((settings, speaker, reader) =>
    {
        settings.Remind = true;
        var a = new Announcement("Microsoft Teams", "Ravi", "", "please open the door") { IsChat = true, Important = true };
        reader.Add(new Heard(DateTime.Now, a, null, false));
        speaker.Say(a with { Reminder = 0 }, settings);
        reader.Pause(DateTime.Now.AddHours(1));
        Assert.Empty(reader.Missed); // the message itself was read before
        reader.Remind(new());
        Assert.False(speaker.Busy);

        reader.Pause(default); // reading goes on
        reader.Remind(new());
        Assert.Equal("Reminder, Microsoft Teams, Ravi: please open the door", Logic.Sentence(Assert.Single(speaker.Stop()), _ => true));
        Assert.Null(reader.Recent[0].Why);
        reader.Remind(new());
        Assert.False(speaker.Busy); // only once
    });

    [Fact]
    public void NoReminderComesAfterTheChoiceIsSwitchedOff() => With((settings, speaker, reader) =>
    {
        settings.Remind = true;
        speaker.Say(new Announcement("Microsoft Teams", "Ravi", "", "please open the door") { IsChat = true, Important = true, Reminder = 0 }, settings);
        reader.Pause(DateTime.Now.AddHours(1));
        settings.Remind = false;
        reader.Remind(new());
        settings.Remind = true;
        reader.Pause(default);
        reader.Remind(new());
        Assert.False(speaker.Busy);
    });

    static Reader.Note Laptop(string text, string chat = "Family", string who = "Ravi") => new(1, "WhatsApp", chat, who, text, IsChat: true);
    static Reader.Note Phone(string text, string title = "Family: Ravi") => Reader.FromPhone(2, "WhatsApp Business", new() { "WhatsApp Business", title, text })!;

    [Fact]
    public void AMessageFromTheLaptopAndThePhoneIsReadOnce() => With((settings, speaker, reader) =>
    {
        // The laptop is first, then the phone, then the laptop again.
        foreach (var note in new[] { Laptop("ok"), Phone("ok"), Phone("see you", "Family (2 messages): Ravi"), Laptop("see you"), Laptop("see you") }) reader.Arrived(note);
        Assert.Equal(new[] { "WhatsApp: ok", "WhatsApp Business: see you", "WhatsApp: see you" }, reader.Recent.Reverse().Select(h => $"{h.What.App}: {h.What.Text}"));
        Assert.Equal(new[] { "ok", "see you", "see you" }, speaker.Stop().Select(a => a.Text));
    });

    [Fact]
    public void PhoneLinkMayShowAMessageTwice() => With((settings, speaker, reader) =>
    {
        foreach (var note in new[] { Phone("ok"), Phone("ok"), Phone("ok", "Family: Sita"), Phone("ok", "Ravi"), Laptop("bye"), Laptop("bye") }) reader.Arrived(note);
        Assert.Equal(new[] { "Ravi in Family", "Sita in Family", " in Ravi", "Ravi in Family", "Ravi in Family" }, reader.Recent.Reverse().Select(h => $"{h.What.Sender} in {h.What.Chat}"));
    });

    /// <summary>When a company hides the text, every mail says the same. Each is a new one, but not the second showing of Phone Link.</summary>
    [Fact]
    public void TheSameWordsLaterAreANewMessage() => With((settings, speaker, reader) =>
    {
        var mail = Reader.FromPhone(1, "Outlook", new() { "Outlook", "You have a new message" })!;
        reader.Arrived(mail);
        reader.Arrived(mail);
        Assert.Single(reader.Recent);
        reader.PhoneRepeats = new(default); // as if the 10 seconds were over
        reader.Arrived(mail);
        Assert.Equal(2, reader.Recent.Count);
    });

    [Fact]
    public void PhoneLinkRepeatsWithinSeconds() => With((settings, speaker, reader) =>
    {
        var now = DateTime.UtcNow;
        Assert.False(reader.PhoneRepeats.Seen("mail", now));
        Assert.True(reader.PhoneRepeats.Seen("mail", now.AddSeconds(9)));
        Assert.False(reader.PhoneRepeats.Seen("mail", now.AddSeconds(20)));
    });

    /// <summary>The word "code" in the name of a group does not make its messages secret, and the switch of the group still counts.</summary>
    [Fact]
    public void AGroupCanBeCalledCodeReview() => With((settings, speaker, reader) =>
    {
        Reader.Note Arriving(uint id, string text) => Reader.FromPhone(id, "Slack", new() { "Slack", "Code review: Ravi", text })!;
        reader.Arrived(Arriving(1, "PR 4821 is ready for you"));
        Assert.Equal("Slack, Ravi in Code review: PR 4821 is ready for you", Logic.Sentence(Assert.Single(speaker.Stop()), _ => true));
        settings.ChatRule("Slack").Set("Code review", false);
        reader.Arrived(Arriving(2, "PR 4822 is ready too"));
        Assert.False(speaker.Busy);
        Assert.Equal(new[] { "Code review" }, settings.Seen["Slack"]);
    });

    /// <summary>The page "Phone and laptop" shows when the phone last sent something, also when the message was read already.</summary>
    [Fact]
    public void TheWindowHearsOfEveryMessageFromThePhone() => With((settings, speaker, reader) =>
    {
        var changes = 0;
        reader.Changed += () => changes++;
        reader.Arrived(Laptop("are you coming to the office today"));
        var before = changes;
        reader.Arrived(Phone("are you coming to the office today"));
        Assert.True(changes > before);
        before = changes;
        reader.Arrived(Phone("are you coming to the office today"));
        Assert.True(changes > before);
    });

    [Theory]
    [InlineData("Instagram", "482910 is your Instagram code", "Tap to copy")]
    [InlineData("Slack", "Slack confirmation code", "ABC-XYZ")]
    [InlineData("Messages", "Your verification code", "4829")]
    [InlineData("WhatsApp Business", "Your login code: 482910", "Tap to copy")]
    [InlineData("Instagram", "Instagram: Your login code", "4829")]
    [InlineData("Messages", "Your code", "Your code: 4829")]
    [InlineData("Slack", "Login code", "Login code: ABC-XYZ")]
    [InlineData("WhatsApp Business", "Verification", "Verification: 4829. Do not share it")]
    public void ACodeInTheTitleIsHidden(string app, string title, string text) => With((settings, speaker, reader) =>
    {
        reader.Arrived(Reader.FromPhone(1, app, new() { app, title, text })!);
        var said = Logic.Sentence(Assert.Single(speaker.Stop()), _ => true);
        Assert.EndsWith("a code, not read aloud", said);
        foreach (var secret in new[] { "482910", "ABC", "4829" })
        {
            Assert.DoesNotContain(secret, said);
            Assert.DoesNotContain(settings.Seen[app], chat => chat.Contains(secret));
        }
    });

    [Fact]
    public void ThePhoneReadsForItself() => With((settings, speaker, reader) =>
    {
        settings.LeaveChats = true;
        reader.Arrived(Phone("hello"));
        reader.Arrived(Reader.FromPhone(3, "Gmail", new() { "Gmail", "Sita", "the papers" })!);
        reader.Arrived(Laptop("good morning"));
        Assert.False(speaker.Busy);
        reader.Arrived(new(4, "Outlook", "Sita", "", "the papers", IsChat: false));
        Assert.Equal("Outlook", Assert.Single(speaker.Stop()).App);
    });

    /// <summary>"Phone Link" was one switch for the whole phone. Who had switched it off must not hear the phone after an update.</summary>
    [Fact]
    public void AppsOfThePhoneStartWithTheChoiceForPhoneLink() => With((settings, speaker, reader) =>
    {
        settings.Apps.Set("Phone Link", false);
        reader.Arrived(Phone("hello"));
        Assert.False(speaker.Busy);
        settings.Apps.Set("WhatsApp Business", true);
        reader.Arrived(Phone("are you there"));
        Assert.Equal("are you there", Assert.Single(speaker.Stop()).Text);
    });

    [Fact]
    public void AStarOnOnlyOneSideStillReminds() => With((settings, speaker, reader) =>
    {
        settings.Remind = true;
        reader.RemindAfter = default;
        settings.SetImportant("WhatsApp", "Family", true);
        reader.Arrived(Phone("call me"));
        reader.Arrived(Laptop("call me") with { Id = 0 }); // number 0 needs no notification centre
        Assert.Single(speaker.Stop());
        reader.Remind(new());
        Assert.Equal("Reminder, WhatsApp Business, Ravi in Family: call me", Logic.Sentence(Assert.Single(speaker.Stop()), _ => true));

        // Missed at first. After the reminder it is not told a second time.
        settings.Enabled = false;
        reader.Arrived(Phone("bring the papers"));
        reader.Arrived(Laptop("bring the papers") with { Id = 0 });
        Assert.Single(reader.Missed);
        settings.Enabled = true;
        reader.Remind(new());
        Assert.Equal("bring the papers", Assert.Single(speaker.Stop()).Text);
        Assert.Empty(reader.Missed);
    });

    [Fact]
    public void AMessageThatWasStoppedDoesNotComeBackFromThePhone() => With((settings, speaker, reader) =>
    {
        reader.Arrived(Laptop("are you coming to the office today"));
        reader.Stop();
        reader.Arrived(Phone("are you coming to the office today"));
        Assert.False(speaker.Busy);
        Assert.Single(reader.Recent);
    });

    [Fact]
    public void ThePhoneIsReadWhenTheLaptopAppIsSwitchedOff() => With((settings, speaker, reader) =>
    {
        settings.Apps.Set("WhatsApp", false);
        reader.Arrived(Laptop("hello"));
        reader.Arrived(Phone("hello"));
        Assert.Equal("WhatsApp Business", Assert.Single(speaker.Stop()).App);
        settings.Apps.Set("WhatsApp", true);
        settings.ChatRule("WhatsApp").Set("Family", false);
        reader.Arrived(Laptop("good morning"));
        reader.Arrived(Phone("good morning"));
        Assert.Equal("WhatsApp Business", Assert.Single(speaker.Stop()).App);
    });

    [Fact]
    public void AMessageThatCameWhileQuietIsMissedOnce() => With((settings, speaker, reader) =>
    {
        reader.Pause(DateTime.Now.AddHours(1));
        reader.Arrived(Laptop("hello"));
        reader.Arrived(Phone("hello"));
        Assert.Equal("WhatsApp", Assert.Single(reader.Missed).What.App);

        reader.Arrived(Laptop("good morning"));
        reader.Pause(default); // reading goes on before the phone sends it
        reader.Arrived(Phone("good morning"));
        Assert.Equal("good morning", Assert.Single(speaker.Stop()).Text);
        Assert.Equal("WhatsApp Business", reader.Recent[0].What.App);
        Assert.Equal("hello", Assert.Single(reader.Missed).What.Text);
        Assert.Equal(2, reader.Recent.Count);
    });

    [Fact]
    public void TheNotificationCentreIsReadOnceToo() => With((settings, speaker, reader) =>
    {
        settings.Apps.Set("Swiggy", false);
        var notes = new[] { Phone("hello"), Laptop("hello"), Laptop("hello"), Reader.FromPhone(3, "Swiggy", new() { "Hungry?", "order now" })!, Reader.FromPhone(4, "Gmail", new() { "Sita", "the papers" })!, Reader.FromPhone(5, "Gmail", new() { "Sita", "the papers" })! };
        Assert.Equal(new[] { "WhatsApp Business: hello", "WhatsApp: hello", "Gmail: the papers" }, reader.Once(notes).Select(a => $"{a.App}: {a.Text}"));
    });

    [Fact]
    public void WhatThePhoneSendsIsTakenApart()
    {
        var note = Phone("dinner is ready", "Family (3 messages): Ravi");
        Assert.Equal(("WhatsApp Business", "Family", "Ravi", "dinner is ready", true, true), (note.App, note.Title, note.Sender, note.Text, note.IsChat, note.FromPhone));
        note = Phone("Note: buy milk", "Sita");
        Assert.Equal(("Sita", "", "Note: buy milk"), (note.Title, note.Sender, note.Text));
        Assert.Null(Reader.FromPhone(1, "WhatsApp Business", new() { "WhatsApp Business", "5 messages from 3 chats" }));
        Assert.Null(Reader.FromPhone(1, "WhatsApp Business", new() { "WhatsApp Business", "WhatsApp Business", "5 messages from 3 chats" }));
        note = Reader.FromPhone(1, "WhatsApp Business", new() { "Sita", "without the line for the app" })!;
        Assert.Equal(("Sita", "without the line for the app"), (note.Title, note.Text));
        note = Reader.FromPhone(1, "Teams", new() { "Teams", "You have a new message" })!; // the company hides what it says
        Assert.Equal(("Teams", "", "You have a new message"), (note.App, note.Title, note.Text));
        note = Reader.FromPhone(1, "Calls", new() { "Sita", "Incoming call" })!;
        Assert.Equal(("Calls", "Sita", "Incoming call"), (note.App, note.Title, note.Text));
        note = Reader.FromPhone(1, "Swiggy", new() { "Swiggy", "Order: on the way", "Ravi brings it", "10 min" })!;
        Assert.Equal(("Order: on the way", "", "Ravi brings it. 10 min", false), (note.Title, note.Sender, note.Text, note.IsChat));
        note = Reader.FromPhone(1, "Weather", new() { "Rain at 5" })!;
        Assert.Equal(("", "Rain at 5"), (note.Title, note.Text));
    }

    [Fact]
    public void WhatTheUserSwitchedOffIsNotCaughtUp() => With((settings, speaker, reader) =>
    {
        foreach (var chat in new[] { "Office", "Ravi" }) reader.Add(new Heard(DateTime.Now, Message(chat, "hello"), "the laptop was locked", true));
        Assert.Equal(2, reader.Missed.Count);
        settings.ChatRule("WhatsApp").Set("Office", false);
        Assert.Equal("Ravi", Assert.Single(reader.Missed).What.Chat);
        settings.Apps.Set("WhatsApp", false);
        Assert.Empty(reader.Missed);
    });

    [Fact]
    public void BusyGroupsDoNotPushOutWhatWasMissed() => With((settings, speaker, reader) =>
    {
        reader.Add(new Heard(DateTime.Now, Message("Ravi", "call me"), "the laptop was locked", true));
        for (var i = 0; i < 60; i++) reader.Add(new Heard(DateTime.Now, Message("Office", $"{i}"), "this chat is switched off", false));
        Assert.Equal(50, reader.Recent.Count);
        Assert.Equal("59", reader.Recent[0].What.Text);
        Assert.Single(reader.Missed);
        for (var i = 0; i < 60; i++) reader.Add(new Heard(DateTime.Now, Message("Ravi", $"read {i}"), null, false));
        Assert.Equal(50, reader.Recent.Count);
        Assert.Equal("read 59", reader.Recent[0].What.Text);
    });
}
