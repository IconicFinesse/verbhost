using System.Text.Json;
using Microsoft.Extensions.Options;
using Verbhost.Daemon.Config;

namespace Verbhost.Daemon.Store;

public sealed record ApprovalRecord(
    string Id,
    DateTimeOffset CreatedUtc,
    string Agent,
    string Verb,
    string ArgsSummary,
    string Status, // pending | approved | denied | executed | failed
    DateTimeOffset? DecidedUtc,
    string Argument = "", // the machine target (container, stack, path)
    string? Outcome = null); // execution result JSON, or the failure text

/// <summary>Approval requests from gated verbs (Phase 3 creates them; the
/// queue, the store, and the deciding UI are Phase 2). Approvals never
/// expire by default (Brauk's call, 2026-12-03) and gated calls never block
/// waiting on one — agents get a pending handle and poll. Records live in
/// approvals.json in the data dir, saved atomically like the config.</summary>
public sealed class ApprovalStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _path;
    private List<ApprovalRecord> _records;

    public ApprovalStore(IOptions<VerbhostOptions> options)
    {
        var dataDir = options.Value.DataDir;
        if (!Path.IsPathRooted(dataDir))
            dataDir = Path.Combine(AppContext.BaseDirectory, dataDir);
        Directory.CreateDirectory(dataDir);
        _path = Path.Combine(dataDir, "approvals.json");
        _records = Load();
    }

    private List<ApprovalRecord> Load()
    {
        if (!File.Exists(_path))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<ApprovalRecord>>(
                File.ReadAllText(_path)) ?? [];
        }
        catch (JsonException)
        {
            return []; // A corrupt queue must never take the daemon down.
        }
    }

    private void SaveLocked()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_records, JsonOpts));
        File.Move(tmp, _path, overwrite: true);
    }

    public IReadOnlyList<ApprovalRecord> All
    {
        get
        {
            lock (_gate)
                return _records.OrderByDescending(r => r.CreatedUtc).ToList();
        }
    }

    public int PendingCount
    {
        get { lock (_gate) return _records.Count(r => r.Status == "pending"); }
    }

    public ApprovalRecord Enqueue(string agent, string verb, string argument, string argsSummary)
    {
        var record = new ApprovalRecord(
            Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
            agent, verb, argsSummary, "pending", null, argument);
        lock (_gate)
        {
            _records.Add(record);
            SaveLocked();
        }
        return record;
    }

    public ApprovalRecord? Get(string id)
    {
        lock (_gate)
            return _records.FirstOrDefault(r => r.Id == id);
    }

    public void Decide(string id, bool approve)
    {
        lock (_gate)
        {
            var idx = _records.FindIndex(r => r.Id == id);
            if (idx < 0 || _records[idx].Status != "pending")
                return;
            _records[idx] = _records[idx] with
            {
                Status = approve ? "approved" : "denied",
                DecidedUtc = DateTimeOffset.UtcNow,
            };
            SaveLocked();
        }
    }

    public void MarkExecuted(string id, string outcome)
    {
        lock (_gate)
        {
            var idx = _records.FindIndex(r => r.Id == id);
            if (idx < 0)
                return;
            _records[idx] = _records[idx] with { Status = "executed", Outcome = outcome };
            SaveLocked();
        }
    }

    public void MarkFailed(string id, string error)
    {
        lock (_gate)
        {
            var idx = _records.FindIndex(r => r.Id == id);
            if (idx < 0)
                return;
            _records[idx] = _records[idx] with { Status = "failed", Outcome = error };
            SaveLocked();
        }
    }
}
