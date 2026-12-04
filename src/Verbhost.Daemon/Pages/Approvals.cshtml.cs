using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Pages;

public sealed class ApprovalsModel(ApprovalStore approvals) : PageModel
{
    public IReadOnlyList<ApprovalRecord> Records { get; private set; } = [];

    public void OnGet() => Records = approvals.All;

    public IActionResult OnPostApprove(string id)
    {
        approvals.Decide(id, approve: true);
        return RedirectToPage();
    }

    public IActionResult OnPostDeny(string id)
    {
        approvals.Decide(id, approve: false);
        return RedirectToPage();
    }
}
