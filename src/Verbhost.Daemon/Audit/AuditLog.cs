using System.Text.Json;
using Microsoft.Extensions.Options;
using Verbhost.Daemon.Config;

namespace Verbhost.Daemon.Audit;

public sealed record AuditEntry(
    DateTimeOffset Ts,
    string Agent,
    string Verb,
    string Tier,
    bool Ok,
    long Ms,
    string? Detail);

/// <summary>Append-only JSONL audit log. Every verb call — allowed, denied,
/// or failed — lands here. The log is the product's memory of who did what;
/// entries are never rewritten, only appended.</summary>
public sealed class AuditLog
{
    private readonly object _gate = new();
    private readonly string _path;

    public AuditLog(IOptions<VerbhostOptions> options)
    {
        var dataDir = options.Value.DataDir;
        if (!Path.IsPathRooted(dataDir))
            dataDir = Path.Combine(AppContext.BaseDirectory, dataDir);

        Directory.CreateDirectory(dataDir);
        _path = Path.Combine(dataDir, "audit.jsonl");
    }

    public string FilePath => _path;

    public void Write(AuditEntry entry)
    {
        var line = JsonSerializer.Serialize(entry);
        lock (_gate)
        {
            File.AppendAllText(_path, line + "\n");
        }
    }
}
