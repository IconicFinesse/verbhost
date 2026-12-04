using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Pages.Agents;

public sealed class IndexModel(ConfigStore store) : PageModel
{
    public List<AgentOptions> Agents { get; private set; } = [];

    public void OnGet() => Agents = store.Current.Agents
        .OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase).ToList();
}
