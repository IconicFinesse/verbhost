using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Pages;

public sealed class LoginModel(ConfigStore store) : PageModel
{
    [BindProperty] public string Password { get; set; } = "";
    public string? Error { get; set; }

    public IActionResult OnGet()
    {
        if (store.Current.Admin.PasswordSha256 is null)
            return RedirectToPage("/Setup");
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToPage("/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var stored = store.Current.Admin.PasswordSha256;
        if (stored is null)
            return RedirectToPage("/Setup");
        if (!AdminAuth.Verify(Password, stored))
        {
            Error = "That password doesn't match.";
            return Page();
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "admin")],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
        return RedirectToPage("/Index");
    }
}
