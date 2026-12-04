using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Pages;

public sealed class AuditModel(AuditLog audit, ConfigStore store) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Agent { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }

    public List<AuditEntry> Entries { get; private set; } = [];
    public List<string> AgentIds { get; private set; } = [];

    public void OnGet()
    {
        AgentIds = store.Current.Agents.Select(a => a.Id)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();

        var all = AuditReader.ReadRecent(audit.FilePath, 500);
        Entries = all
            .Where(e => string.IsNullOrEmpty(Agent) ||
                        string.Equals(e.Agent, Agent, StringComparison.OrdinalIgnoreCase))
            .Where(e => Status switch
            {
                "ok" => e.Ok,
                "refused" => !e.Ok,
                _ => true,
            })
            .Take(100)
            .ToList();
    }
}
