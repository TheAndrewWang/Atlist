namespace Atlist.Models;

// One scheduled reminder on one device (docs/proposals/schedule-protocol.md, not agreed yet).
public class Reminder
{
    public const int EveryDay = 0b111_1111;
    public const int Weekdays = 0b001_1111;
    public const int Weekends = 0b110_0000;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string DeviceId { get; set; } = "";
    public int Hour { get; set; } = 8;      // 0-23, local time
    public int Minute { get; set; }         // 0-59
    public int Days { get; set; } = EveryDay; // bit 0 = Monday ... bit 6 = Sunday
    public string Line1 { get; set; } = "";
    public string Line2 { get; set; } = "";
    public bool Beep { get; set; } = true;
    public HoldMode Hold { get; set; }
}
