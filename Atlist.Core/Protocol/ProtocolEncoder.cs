namespace Atlist.Protocol;

using System.Globalization;
using Atlist.Models;

// Turns models into the exact strings in docs/Protocol.md ("Payloads"), and back.
// Every method throws on data that breaks the rules: callers are meant to validate first,
// so bad data reaching this class is a bug, and it should be loud.
public static class ProtocolEncoder
{
    // message: line1|line2|beep|hold   e.g. "Take meds|With breakfast|1|0"
    public static string EncodeMessage(Message m)
    {
        ArgumentNullException.ThrowIfNull(m);
        RequireText(m.Line1, nameof(m.Line1));
        RequireText(m.Line2, nameof(m.Line2));
        if (!Enum.IsDefined(m.Hold))
            throw new ArgumentOutOfRangeException(nameof(m), m.Hold, "Hold must be 0, 1 or 2.");

        return Join(m.Line1, m.Line2, Bit(m.Beep), Number((int)m.Hold));
    }

    // clock: epoch|offset   e.g. "1793122440|-240"
    public static string EncodeClock(DateTimeOffset now)
    {
        long epoch = now.ToUnixTimeSeconds();          // UTC seconds, whatever the offset
        int offset = (int)now.Offset.TotalMinutes;      // e.g. -240 for EDT
        return Join(Number(epoch), Number(offset));
    }

    // config: name|rest1|rest2|resetHours|highPriority   e.g. "Take Meds|TAKE MEDS|Due 8:00 AM|12|1"
    public static string EncodeConfig(Device d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Name.Length == 0)
            throw new ArgumentException("Name needs at least 1 character.", nameof(d));
        RequireText(d.Name, nameof(d.Name));
        RequireText(d.RestLine1, nameof(d.RestLine1));
        RequireText(d.RestLine2, nameof(d.RestLine2));
        if (d.ResetHours < ProtocolRules.MinResetHours || d.ResetHours > ProtocolRules.MaxResetHours)
            throw new ArgumentOutOfRangeException(nameof(d), d.ResetHours,
                $"ResetHours must be {ProtocolRules.MinResetHours}-{ProtocolRules.MaxResetHours}.");

        return Join(d.Name, d.RestLine1, d.RestLine2, Number(d.ResetHours), Bit(d.HighPriority));
    }

    // press: count   e.g. "7" -> 7
    public static int ParsePress(string payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        // NumberStyles.None: digits only. No spaces, no "+" or "-", no "1,000".
        if (!int.TryParse(payload, NumberStyles.None, CultureInfo.InvariantCulture, out int count))
            throw new FormatException($"Press payload must be a whole number, got \"{payload}\".");
        return count;
    }

    // --- helpers ---

    private static void RequireText(string text, string field)
    {
        string problem = ProtocolRules.CheckText(text);
        if (problem != "")
            throw new ArgumentException($"{field}: {problem}", field);
    }

    private static string Join(params string[] fields) => string.Join(ProtocolRules.Separator, fields);

    private static string Bit(bool value) => value ? "1" : "0";

    // InvariantCulture: always "-240" with an ASCII minus, whatever language the phone is set to.
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
