using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Store;
using Verbhost.Daemon.Verbs;

namespace Verbhost.Daemon.Pages;

public sealed class MatrixModel(ConfigStore store) : PageModel
{
    public List<AgentOptions> Agents { get; private set; } = [];
    public IReadOnlyList<string> Scopes => VerbCatalog.LiveScopes;
    public bool Saved { get; private set; }

    public void OnGet() => Load();

    public IActionResult OnPost()
    {
        var form = Request.Form;
        store.Mutate(o =>
        {
            foreach (var agent in o.Agents)
            {
                // Preserve scopes the matrix doesn't show (wildcards, future
                // verbs), then apply the matrix's verdict on the live ones.
                var kept = agent.Scopes
                    .Where(s => !Scopes.Contains(s, StringComparer.OrdinalIgnoreCase));
                var granted = Scopes.Where(scope =>
                    form.ContainsKey($"grant_{agent.Id}_{scope}"));
                agent.Scopes = kept.Concat(granted)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        });
        Load();
        Saved = true;
        return Page();
    }

    private void Load() => Agents = store.Current.Agents
        .OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase).ToList();
}
