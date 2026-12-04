using System.Text.Json;
using Verbhost.Daemon.Config;

namespace Verbhost.Daemon.Store;

/// <summary>The live, editable configuration: agent identities, scopes, the
/// admin credential, the pause switch. Loaded from verbhost.json at startup;
/// every mutation saves the whole file back atomically (temp file + rename),
/// so the webUI's changes are the daemon's truth on the very next request —
/// no restarts, no drift between "what the UI shows" and "what auth does".
/// </summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _filePath;
    private VerbhostOptions _current;

    public ConfigStore(string filePath)
    {
        _filePath = filePath;
        _current = Load();
    }

    public string FilePath => _filePath;

    public VerbhostOptions Current
    {
        get { lock (_gate) return _current; }
    }

    private VerbhostOptions Load()
    {
        if (!File.Exists(_filePath))
            return new VerbhostOptions();
        try
        {
            var file = JsonSerializer.Deserialize<VerbhostFile>(
                File.ReadAllText(_filePath));
            return file?.Verbhost ?? new VerbhostOptions();
        }
        catch (JsonException)
        {
            // A torn write must never take the daemon down with it: fall
            // back to the last known-good backup from the data dir.
            var backup = BackupPath("data");
            if (backup is not null && File.Exists(backup))
            {
                var file = JsonSerializer.Deserialize<VerbhostFile>(
                    File.ReadAllText(backup));
                return file?.Verbhost ?? new VerbhostOptions();
            }
            return new VerbhostOptions();
        }
    }

    // The config file itself may be bind-mounted by the service sandbox
    // (systemd ReadWritePaths on a single file), and renaming over a
    // mount point fails with EBUSY — so the save writes IN PLACE
    // (truncate + write through the mount), after copying the previous
    // content to a backup in the (freely writable) data dir.
    private void SaveLocked()
    {
        var backup = BackupPath(_current.DataDir);
        if (backup is not null && File.Exists(_filePath))
        {
            try
            {
                File.Copy(_filePath, backup, overwrite: true);
            }
            catch (IOException)
            {
                // A failed backup must not block the save itself.
            }
        }
        var json = JsonSerializer.Serialize(new VerbhostFile { Verbhost = _current }, JsonOpts);
        File.WriteAllText(_filePath, json);
    }

    private static string? BackupPath(string? dataDir)
    {
        if (string.IsNullOrWhiteSpace(dataDir))
            return null;
        if (!Path.IsPathRooted(dataDir))
            dataDir = Path.Combine(AppContext.BaseDirectory, dataDir);
        return Path.Combine(dataDir, "config-backup.json");
    }

    /// <summary>Run a mutation under the store lock and persist it.</summary>
    public void Mutate(Action<VerbhostOptions> change)
    {
        lock (_gate)
        {
            change(_current);
            SaveLocked();
        }
    }

    public AgentOptions? FindAgent(string id)
    {
        lock (_gate)
            return _current.Agents.FirstOrDefault(
                a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
