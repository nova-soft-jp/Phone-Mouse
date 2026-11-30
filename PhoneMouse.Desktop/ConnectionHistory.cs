using System.IO;
using System.Text.Json;

namespace PhoneMouse.Desktop;

internal sealed record ConnectionHistoryEntry(DateTimeOffset Time, string Event, string Reason)
{
    public string TimeLabel => Time.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");
}

internal static class ConnectionHistoryStore
{
    private const int MaximumEntries = 100;
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PhoneMouse", "connection-history.json");

    public static List<ConnectionHistoryEntry> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            return JsonSerializer.Deserialize<List<ConnectionHistoryEntry>>(File.ReadAllText(FilePath))?
                .Take(MaximumEntries).ToList() ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public static void Append(List<ConnectionHistoryEntry> entries, ConnectionHistoryEntry entry)
    {
        entries.Insert(0, entry);
        if (entries.Count > MaximumEntries) entries.RemoveRange(MaximumEntries, entries.Count - MaximumEntries);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(entries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the session usable even if Windows blocks writing the optional history file.
        }
    }
}
