using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Pages;

public sealed class SetupModel(ConfigStore store) : PageModel
{
    [BindProperty] public string Password { get; set; } = "";
    [BindProperty] public string Confirm { get; set; } = "";
    public string? Error { get; set; }

    public IActionResult OnGet()
    {
        if (store.Current.Admin.PasswordSha256 is not null)
            return RedirectToPage("/Login");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (store.Current.Admin.PasswordSha256 is not null)
            return RedirectToPage("/Login");
        if (Password.Length < 8)
        {
            Error = "Use at least 8 characters.";
            return Page();
        }
        if (Password != Confirm)
        {
            Error = "The two passwords don't match.";
            return Page();
        }

        var hash = AdminAuth.Hash(Password);
        store.Mutate(o => o.Admin.PasswordSha256 = hash);
        await SignInAsync();
        return RedirectToPage("/Index");
    }

    private async Task SignInAsync()
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "admin")],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
    }
}
