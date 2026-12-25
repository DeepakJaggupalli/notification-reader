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
