namespace Atlist.Tests;

using Atlist.Models;
using Atlist.Protocol;

// Each "Example" test uses the example string from docs/Protocol.md word for word.
// If one fails, either the code or the doc is wrong, and the team must agree which.
public class ProtocolEncoderTests
{
    // ---------- message ----------

    [Fact]
    public void EncodeMessage_MatchesProtocolExample()
    {
        var m = new Message { Line1 = "Take meds", Line2 = "With breakfast", Beep = true, Hold = HoldMode.UntilPressed };

        Assert.Equal("Take meds|With breakfast|1|0", ProtocolEncoder.EncodeMessage(m));
    }

    [Fact]
    public void EncodeMessage_AllowsEmptyLinesAndOtherHoldModes()
    {
        var m = new Message { Line1 = "", Line2 = "", Beep = false, Hold = HoldMode.NextReminder };

        Assert.Equal("||0|2", ProtocolEncoder.EncodeMessage(m));
    }

    [Fact]
    public void EncodeMessage_AllowsExactly16Characters()
    {
        var m = new Message { Line1 = "1234567890123456" };

        Assert.StartsWith("1234567890123456|", ProtocolEncoder.EncodeMessage(m));
    }

    // [Theory] runs the same test once per [InlineData] row.
    [Theory]
    [InlineData("Drink|water")]        // separator
    [InlineData("12345678901234567")]  // 17 characters
    [InlineData("Café")]               // not ASCII
    [InlineData("Hi 👋")]              // emoji
    [InlineData("Tab\there")]          // control character
    public void EncodeMessage_ThrowsOnBadText(string bad)
    {
        var m = new Message { Line1 = bad };

        Assert.Throws<ArgumentException>(() => ProtocolEncoder.EncodeMessage(m));
    }

    [Fact]
    public void EncodeMessage_ThrowsOnUnknownHold()
    {
        var m = new Message { Hold = (HoldMode)7 };

        Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolEncoder.EncodeMessage(m));
    }

    // ---------- clock ----------

    [Fact]
    public void EncodeClock_MatchesProtocolExample()
    {
        // 1793122440 seconds after 1970 (UTC), seen from a phone on EDT (UTC-4).
        var now = DateTimeOffset.FromUnixTimeSeconds(1793122440).ToOffset(TimeSpan.FromHours(-4));

        Assert.Equal("1793122440|-240", ProtocolEncoder.EncodeClock(now));
    }

    [Fact]
    public void EncodeClock_EpochDoesNotDependOnTimeZone()
    {
        var utc = DateTimeOffset.FromUnixTimeSeconds(1793122440);
        var india = utc.ToOffset(TimeSpan.FromMinutes(330)); // UTC+5:30

        Assert.Equal("1793122440|0", ProtocolEncoder.EncodeClock(utc));
        Assert.Equal("1793122440|330", ProtocolEncoder.EncodeClock(india));
    }

    // ---------- config ----------

    private static Device ExampleDevice() => new()
    {
        Name = "Take Meds", RestLine1 = "TAKE MEDS", RestLine2 = "Due 8:00 AM",
        ResetHours = 12, HighPriority = true,
    };

    [Fact]
    public void EncodeConfig_MatchesProtocolExample()
    {
        Assert.Equal("Take Meds|TAKE MEDS|Due 8:00 AM|12|1", ProtocolEncoder.EncodeConfig(ExampleDevice()));
    }

    [Fact]
    public void EncodeConfig_ThrowsOnEmptyName()
    {
        var d = ExampleDevice();
        d.Name = "";

        Assert.Throws<ArgumentException>(() => ProtocolEncoder.EncodeConfig(d));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(169)]
    public void EncodeConfig_ThrowsOnResetHoursOutOfRange(int hours)
    {
        var d = ExampleDevice();
        d.ResetHours = hours;

        Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolEncoder.EncodeConfig(d));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(168)]
    public void EncodeConfig_AllowsResetHoursAtTheLimits(int hours)
    {
        var d = ExampleDevice();
        d.ResetHours = hours;

        Assert.EndsWith($"|{hours}|1", ProtocolEncoder.EncodeConfig(d));
    }

    // ---------- press ----------

    [Theory]
    [InlineData("7", 7)]   // Protocol.md example
    [InlineData("0", 0)]
    [InlineData("1234", 1234)]
    public void ParsePress_ReadsTheCount(string payload, int expected)
    {
        Assert.Equal(expected, ProtocolEncoder.ParsePress(payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData(" 7")]
    [InlineData("seven")]
    [InlineData("99999999999")] // too big for an int
    public void ParsePress_ThrowsOnGarbage(string payload)
    {
        Assert.Throws<FormatException>(() => ProtocolEncoder.ParsePress(payload));
    }

    // ---------- schedule (proposal, docs/proposals/schedule-protocol.md) ----------

    [Fact]
    public void EncodeReminder_MatchesProposalExample()
    {
        var r = new Reminder { Hour = 8, Minute = 0, Days = Reminder.EveryDay, Line1 = "TAKE MEDS", Line2 = "With breakfast", Beep = true, Hold = HoldMode.UntilPressed };

        Assert.Equal("add|08:00|1111111|TAKE MEDS|With breakfast|1|0", ProtocolEncoder.EncodeReminder(r));
    }

    [Fact]
    public void EncodeReminder_WritesWeekdaysMondayFirstAndPadsTime()
    {
        var r = new Reminder { Hour = 20, Minute = 5, Days = Reminder.Weekdays, Line1 = "A", Line2 = "", Beep = false, Hold = HoldMode.NextReminder };

        Assert.Equal("add|20:05|1111100|A||0|2", ProtocolEncoder.EncodeReminder(r));
    }

    [Fact]
    public void EncodeReminder_WeekendsAreTheLastTwoCharacters()
    {
        var r = new Reminder { Days = Reminder.Weekends, Line1 = "x" };

        Assert.Contains("|0000011|", ProtocolEncoder.EncodeReminder(r));
    }

    [Theory]
    [InlineData(24, 0, Reminder.EveryDay)]   // hour out of range
    [InlineData(8, 60, Reminder.EveryDay)]   // minute out of range
    [InlineData(8, 0, 0)]                    // no days
    [InlineData(8, 0, 128)]                  // more than 7 days
    public void EncodeReminder_RejectsBadTimeOrDays(int hour, int minute, int days)
    {
        var r = new Reminder { Hour = hour, Minute = minute, Days = days, Line1 = "x" };

        Assert.ThrowsAny<ArgumentException>(() => ProtocolEncoder.EncodeReminder(r));
    }

    [Fact]
    public void EncodeReminder_RejectsSeparatorInText()
    {
        var r = new Reminder { Line1 = "a|b" };

        Assert.Throws<ArgumentException>(() => ProtocolEncoder.EncodeReminder(r));
    }
}
