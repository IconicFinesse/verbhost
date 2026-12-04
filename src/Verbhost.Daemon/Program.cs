using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Client;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Store;
using Verbhost.Daemon.Tools;

// Break-glass helpers, before anything else runs:
//   verbhost --hash-token <token>     hash a token (or password) for config
//   verbhost --reset-admin            clear the webUI admin credential, so
//                                     the setup screen offers itself again
//   verbhost --client-test ...        built-in MCP conformance check
if (args.Length >= 2 && args[0] == "--hash-token")
{
    var hash = SHA256.HashData(Encoding.UTF8.GetBytes(args[1]));
    Console.WriteLine(Convert.ToHexString(hash).ToLowerInvariant());
    return 0;
}

if (args.Length >= 1 && args[0] == "--client-test")
{
    return await ClientTest.RunAsync(args[1..]);
}

var builder = WebApplication.CreateBuilder(args);

// Agent identities and scopes live in verbhost.json next to the binary (or
// the working directory) — never in the repo's appsettings.json.
var configPath = new[]
    {
        Path.Combine(Directory.GetCurrentDirectory(), "verbhost.json"),
        Path.Combine(AppContext.BaseDirectory, "verbhost.json"),
    }
    .FirstOrDefault(File.Exists)
    ?? Path.Combine(AppContext.BaseDirectory, "verbhost.json");

builder.Configuration.AddJsonFile(configPath, optional: true, reloadOnChange: false);
builder.Services.Configure<VerbhostOptions>(builder.Configuration.GetSection("Verbhost"));

var bootstrap = builder.Configuration.GetSection("Verbhost").Get<VerbhostOptions>()
    ?? new VerbhostOptions();
var dataDir = Path.IsPathRooted(bootstrap.DataDir)
    ? bootstrap.DataDir
    : Path.Combine(AppContext.BaseDirectory, bootstrap.DataDir);
Directory.CreateDirectory(dataDir);

// One source of truth for the port split: the config section. Kestrel
// listens on both; the port gate below decides what each port may serve.
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(bootstrap.McpPort);
    options.ListenAnyIP(bootstrap.UiPort);
});

// Cookie keys live in the data dir so admin sessions survive restarts
// (and so the systemd sandbox only needs that one writable tree).
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "dp-keys")));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.LogoutPath = "/Logout";
        options.Cookie.Name = "verbhost.admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Setup");
});

builder.Services.AddSingleton(new ConfigStore(configPath));
builder.Services.AddSingleton<AuditLog>();
builder.Services.AddSingleton<ApprovalStore>();
builder.Services.AddHttpContextAccessor();

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new ModelContextProtocol.Protocol.Implementation
        {
            Name = "Verbhost",
            Version = "0.3.3",
        };
    })
    .WithHttpTransport()
    .WithTools<InfoTools>()
    .WithTools<HostTools>()
    .WithTools<DockerTools>()
    .WithTools<FilesTools>()
    .WithTools<StacksTools>()
    .WithTools<SystemdTools>()
    .WithTools<GatedTools>()
    .WithTools<ApprovalsTools>();

var app = builder.Build();

// --reset-admin: clear the admin credential and exit (host-shell access
// is the authorization; the setup screen then offers itself once more).
if (args.Contains("--reset-admin"))
{
    var store = app.Services.GetRequiredService<ConfigStore>();
    store.Mutate(o => o.Admin.PasswordSha256 = null);
    Console.WriteLine("Admin credential cleared. The webUI setup screen is available again.");
    return 0;
}

// The port gate: the MCP port serves only /mcp and /healthz; the UI port
// serves only the webUI and /healthz. Each door shows nothing of the other.
app.Use(async (context, next) =>
{
    var port = context.Connection.LocalPort;
    var isMcpPath = context.Request.Path.StartsWithSegments("/mcp");
    var isHealth = context.Request.Path.StartsWithSegments("/healthz");
    if (!isHealth && ((port == bootstrap.McpPort && !isMcpPath) ||
                      (port == bootstrap.UiPort && isMcpPath)))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});

app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<TokenAuthMiddleware>();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok", server = "Verbhost" }));
app.MapMcp("/mcp");
app.MapRazorPages();

app.Run();
return 0;
