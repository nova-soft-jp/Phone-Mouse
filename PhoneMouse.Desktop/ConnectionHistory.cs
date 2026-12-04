using System.IO;
using System.Text.Json;

namespace PhoneMouse.Desktop;

internal sealed record ConnectionHistoryEntry(DateTimeOffset Time, string Event, string Reason)
{
    public string TimeLabel => Time.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");
}

internal sealed record ConnectionHistoryRow(ConnectionHistoryEntry Entry, string? RelatedTimeLabel = null)
{
    public string Event => Entry.Event;
    public string Reason => Entry.Reason;
    public string TimeLabel => Entry.TimeLabel;

    public static ConnectionHistoryRow[] Create(IReadOnlyList<ConnectionHistoryEntry> entries)
    {
        var rows = entries.Select(entry => new ConnectionHistoryRow(entry)).ToArray();
        var connectedIndex = -1;

        // Pair events in time order, including entries saved by older releases.
        for (var index = rows.Length - 1; index >= 0; index--)
        {
            var row = rows[index];
            if (row.Event == "接続")
            {
                connectedIndex = index;
            }
            else if (connectedIndex >= 0 && row.Event is "切断" or "一時中断" or "エラー")
            {
                var connected = rows[connectedIndex];
                var label = row.Event == "一時中断" ? "中断時刻" : "切断時刻";
                rows[connectedIndex] = connected with { RelatedTimeLabel = $"{label}　{row.TimeLabel}" };
                rows[index] = row with { RelatedTimeLabel = $"接続時刻　{connected.TimeLabel}" };
                connectedIndex = -1;
            }
        }

        return rows;
    }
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
