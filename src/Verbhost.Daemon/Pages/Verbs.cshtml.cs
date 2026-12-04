using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Verbs;

namespace Verbhost.Daemon.Pages;

public sealed class VerbsModel : PageModel
{
    public IReadOnlyList<VerbInfo> Verbs => VerbCatalog.All;
    public void OnGet()
    {
    }
}
