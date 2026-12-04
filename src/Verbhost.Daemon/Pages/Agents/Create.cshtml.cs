using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Store;
using Verbhost.Daemon.Verbs;

namespace Verbhost.Daemon.Pages.Agents;

public sealed class CreateModel(ConfigStore store) : PageModel
{
    [BindProperty] public string AgentId { get; set; } = "";
    [BindProperty] public List<string> SelectedScopes { get; set; } = [];
    public IReadOnlyList<string> AllScopes => VerbCatalog.LiveScopes;
    public string? Error { get; set; }
    public string? NewToken { get; set; }
    public string? CreatedId { get; set; }

    public void OnGet()
    {
    }

    public IActionResult OnPost()
    {
        var id = (AgentId ?? "").Trim();
        if (id.Length == 0 || id.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_' or '.')))
        {
            Error = "Give the identity an id: letters, digits, dashes, underscores, dots.";
            return Page();
        }
        if (store.FindAgent(id) is not null)
        {
            Error = $"An identity named '{id}' already exists.";
            return Page();
        }

        var token = AdminAuth.NewToken();
        var agent = new AgentOptions
        {
            Id = id,
            TokenSha256 = AdminAuth.Hash(token),
            Scopes = SelectedScopes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        };
        store.Mutate(o => o.Agents.Add(agent));

        CreatedId = id;
        NewToken = token;
        return Page();
    }
}
