using System.Text.Json;

namespace Verbhost.Daemon.Audit;

/// <summary>Reads the append-only audit log back for the webUI. Tolerant by
/// design: a torn final line (crash mid-append) is skipped, never fatal.</summary>
public static class AuditReader
{
    public static List<AuditEntry> ReadRecent(string path, int maxEntries = 500)
    {
        var entries = new List<AuditEntry>();
        if (!File.Exists(path))
            return entries;

        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                var entry = JsonSerializer.Deserialize<AuditEntry>(line);
                if (entry is not null)
                    entries.Add(entry);
            }
            catch (JsonException)
            {
                // Skip the torn line, keep the rest of the log.
            }
        }

        entries.Reverse(); // newest first
        return entries.Take(maxEntries).ToList();
    }
}
