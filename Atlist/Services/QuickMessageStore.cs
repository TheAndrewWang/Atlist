namespace Atlist.Services;

using System.Diagnostics;
using System.Text.Json;

public sealed class QuickMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Category { get; set; } = "";
    public string Line1 { get; set; } = "";
    public string Line2 { get; set; } = "";
    public int UseCount { get; set; }
}

// Quick messages (step 7.2): saved message templates with a use count, kept in Preferences.
// Starts with the examples from Design.pdf page 4 (use counts start at 0).
public sealed class QuickMessageStore
{
    private const string Key = "quickMessages";
    public const string MyMessages = "My messages"; // category for ones the caregiver adds

    private readonly List<QuickMessage> _items;

    public QuickMessageStore() => _items = Load();

    // Grouped by category, most used first inside each.
    public IReadOnlyList<QuickMessage> GetAll()
    {
        lock (_items)
            return _items.OrderBy(q => q.Category == MyMessages ? 0 : 1) // the caregiver's own on top
                         .ThenBy(q => q.Category)
                         .ThenByDescending(q => q.UseCount)
                         .ToList();
    }

    public void Add(string line1, string line2)
    {
        lock (_items) _items.Add(new QuickMessage { Category = MyMessages, Line1 = line1, Line2 = line2 });
        Save();
    }

    public void Remove(Guid id)
    {
        lock (_items) _items.RemoveAll(q => q.Id == id);
        Save();
    }

    public void MarkUsed(Guid id)
    {
        lock (_items)
        {
            var item = _items.FirstOrDefault(q => q.Id == id);
            if (item is null)
                return;
            item.UseCount++;
        }
        Save();
    }

    private static List<QuickMessage> Load()
    {
        string json = Preferences.Default.Get(Key, "");
        if (json != "")
        {
            try
            {
                return JsonSerializer.Deserialize<List<QuickMessage>>(json) ?? Defaults();
            }
            catch (JsonException ex)
            {
                Debug.WriteLine($"[QuickMessages] saved list unreadable: {ex.Message}");
            }
        }
        return Defaults();
    }

    private static List<QuickMessage> Defaults() => new()
    {
        new() { Category = "Reminders", Line1 = "Drink water", Line2 = "Glass by sink" },
        new() { Category = "Reminders", Line1 = "Lunch in fridge", Line2 = "Top shelf" },
        new() { Category = "Reminders", Line1 = "Take a short", Line2 = "walk outside" },
        new() { Category = "Reassurance", Line1 = "Good morning!", Line2 = "Have a nice day" },
        new() { Category = "Reassurance", Line1 = "Family visit", Line2 = "today at 3 PM" },
        new() { Category = "Reassurance", Line1 = "Time to rest", Line2 = "Sleep well" },
    };

    private void Save()
    {
        string json;
        lock (_items) json = JsonSerializer.Serialize(_items);
        Preferences.Default.Set(Key, json);
    }
}
