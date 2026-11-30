namespace Atlist.Protocol;

// The input rules from docs/Protocol.md ("Rules"), in one place.
// Used by the screens (to show the caregiver what's wrong) and by ProtocolEncoder (to refuse bad data).
public static class ProtocolRules
{
    public const int MaxTextLength = 16; // LCD width
    public const char Separator = '|';
    public const int MinResetHours = 1;
    public const int MaxResetHours = 168;
    public const int MaxReminders = 20; // per device (schedule proposal, not agreed yet)

    // Returns "" when the text is allowed, otherwise a reason a caregiver can read.
    public static string CheckText(string text)
    {
        if (text.Length > MaxTextLength)
            return $"Use at most {MaxTextLength} characters.";

        foreach (char c in text)
        {
            if (c == Separator)
                return $"\"{Separator}\" isn't allowed.";
            if (c < 32 || c > 126) // printable ASCII only
                return "Only letters, numbers and basic punctuation. No emoji or accents.";
        }
        return "";
    }
}
