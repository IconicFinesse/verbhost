using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Pages;

public sealed class IndexModel(ConfigStore store, ApprovalStore approvals, AuditLog audit)
    : PageModel
{
    public int AgentCount { get; private set; }
    public int EnabledCount { get; private set; }
    public int PendingCount { get; private set; }
    public bool Paused { get; private set; }
    public List<AuditEntry> Recent { get; private set; } = [];

    public void OnGet()
    {
        var current = store.Current;
        AgentCount = current.Agents.Count;
        EnabledCount = current.Agents.Count(a => !a.Disabled);
        PendingCount = approvals.PendingCount;
        Paused = current.Admin.Paused;
        Recent = AuditReader.ReadRecent(audit.FilePath, 8);
    }

    public IActionResult OnPostPause()
    {
        store.Mutate(o => o.Admin.Paused = true);
        return RedirectToPage();
    }

    public IActionResult OnPostResume()
    {
        store.Mutate(o => o.Admin.Paused = false);
        return RedirectToPage();
    }
}
