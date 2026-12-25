using System;
using NotificationReader;
using Xunit;

/// <summary>What is new in a pop-up of Teams. The lines are separated by bars here.</summary>
public class TeamsTests
{
    [Theory]
    [InlineData("", "Ravi|hello", "Ravi|hello")]
    [InlineData("Ravi|hello", "Ravi|hello", "")]
    [InlineData("Ravi|hello", "Ravi|second one", "Ravi|second one")]
    [InlineData("Ravi|ok", "Sita|ok", "Sita|ok")]
    [InlineData("Ravi|hello", "Ravi|hello|Sita|hi", "Sita|hi")]
    [InlineData("Ravi|hello", "Sita|hi|Ravi|hello", "Sita|hi")]
    [InlineData("Ravi|hello|Sita|hi", "Sita|hi", "")]
    [InlineData("Ravi|hello|Sita|hi", "Sita|hi|Anita|lunch?", "Anita|lunch?")]
    [InlineData("", "Meeting started", "Meeting started")]
    public void OnlyWhatIsNew(string old, string now, string fresh) =>
        Assert.Equal(Lines(fresh), TeamsPopups.NewIn(Lines(old), Lines(now)));

    [Theory]
    [InlineData("Ravi|hello", "Ravi", "hello")]
    [InlineData("Ravi|Project team|hello", "Ravi", "Project team. hello")]
    [InlineData("Meeting started", "", "Meeting started")]
    [InlineData("Ravi 10:32 AM|see you at 10:30", "Ravi", "see you at 10:30")]
    [InlineData("Ravi|5 min ago|hello", "Ravi", "hello")]
    [InlineData("Ravi|10:30", "Ravi", "10:30")]
    [InlineData("Ravi|now", "Ravi", "now")]
    [InlineData("Ravi|now|hello", "Ravi", "hello")]
    [InlineData("Meeting now|Weekly plan", "Meeting now", "Weekly plan")]
    public void TheFirstLineIsTheName(string lines, string title, string text) =>
        Assert.Equal((title, text), TeamsPopups.Split(Lines(lines)));

    [Theory]
    [InlineData("19:meeting_abc@thread.v2", true)]
    [InlineData("19:abc@thread.v2", true)]
    [InlineData("19:one_two@unq.gbl.spaces", false)]
    [InlineData("19:uni01_abc@thread.v2", false)]
    [InlineData("19:abc@thread.tacv2", false)] // a channel
    [InlineData("48:notes", false)]
    [InlineData("", false)]
    public void Groups(string id, bool isGroup) => Assert.Equal(isGroup, TeamsPopups.IsGroup(id));

    static string[] Lines(string s) => s.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
}
