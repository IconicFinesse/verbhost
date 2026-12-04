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
        var json = File.ReadAllText(_filePath);
        var file = JsonSerializer.Deserialize<VerbhostFile>(json);
        return file?.Verbhost ?? new VerbhostOptions();
    }

    private void SaveLocked()
    {
        var json = JsonSerializer.Serialize(new VerbhostFile { Verbhost = _current }, JsonOpts);
        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _filePath, overwrite: true);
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
