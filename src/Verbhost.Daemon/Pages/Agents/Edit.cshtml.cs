using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Store;
using Verbhost.Daemon.Verbs;

namespace Verbhost.Daemon.Pages.Agents;

public sealed class EditModel(ConfigStore store) : PageModel
{
    [BindProperty(SupportsGet = true)] public string Id { get; set; } = "";
    [BindProperty] public List<string> SelectedScopes { get; set; } = [];
    [BindProperty] public string ExtraScopes { get; set; } = "";
    [BindProperty] public string AllowedRootsText { get; set; } = "";
    [BindProperty] public bool Disabled { get; set; }

    public IReadOnlyList<string> AllScopes => VerbCatalog.LiveScopes;
    public string? Error { get; set; }
    public string? NewToken { get; set; }
    public bool Found { get; private set; }

    public IActionResult OnGet()
    {
        var agent = store.FindAgent(Id);
        if (agent is null)
        {
            Found = false;
            return Page();
        }
        Found = true;
        SelectedScopes = agent.Scopes
            .Where(s => AllScopes.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
        ExtraScopes = string.Join(", ", agent.Scopes
            .Where(s => !AllScopes.Contains(s, StringComparer.OrdinalIgnoreCase)));
        AllowedRootsText = string.Join("\n", agent.AllowedRoots);
        Disabled = agent.Disabled;
        return Page();
    }

    public IActionResult OnPostSave()
    {
        var agent = store.FindAgent(Id);
        if (agent is null)
        {
            Found = false;
            return Page();
        }

        var scopes = SelectedScopes
            .Concat((ExtraScopes ?? "").Split([',', '\n', ' '],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var roots = (AllowedRootsText ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        store.Mutate(o =>
        {
            var a = o.Agents.First(x => x.Id == agent.Id);
            a.Scopes = scopes;
            a.AllowedRoots = roots;
            a.Disabled = Disabled;
        });
        return RedirectToPage("/Agents/Index");
    }

    public IActionResult OnPostRotate()
    {
        var agent = store.FindAgent(Id);
        if (agent is null)
        {
            Found = false;
            return Page();
        }
        Found = true;
        var token = AdminAuth.NewToken();
        var hash = AdminAuth.Hash(token);
        store.Mutate(o => o.Agents.First(x => x.Id == agent.Id).TokenSha256 = hash);
        NewToken = token;
        // Re-populate the form fields for the re-render.
        SelectedScopes = agent.Scopes
            .Where(s => AllScopes.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
        ExtraScopes = string.Join(", ", agent.Scopes
            .Where(s => !AllScopes.Contains(s, StringComparer.OrdinalIgnoreCase)));
        AllowedRootsText = string.Join("\n", agent.AllowedRoots);
        Disabled = agent.Disabled;
        return Page();
    }

    public IActionResult OnPostDelete()
    {
        store.Mutate(o => o.Agents.RemoveAll(
            a => string.Equals(a.Id, Id, StringComparison.OrdinalIgnoreCase)));
        return RedirectToPage("/Agents/Index");
    }
}
