using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Protocol;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Client;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Tools;

// Break-glass helper: hash a token for the config file without running the
// server. Usage: verbhost --hash-token <token>
if (args.Length >= 2 && args[0] == "--hash-token")
{
    var hash = SHA256.HashData(Encoding.UTF8.GetBytes(args[1]));
    Console.WriteLine(Convert.ToHexString(hash).ToLowerInvariant());
    return 0;
}

// Built-in conformance check: connect as a client and exercise the verbs.
// Usage: verbhost --client-test <endpoint> <tokenFile> [limitedTokenFile]
if (args.Length >= 2 && args[0] == "--client-test")
{
    return await ClientTest.RunAsync(args[1..]);
}

var builder = WebApplication.CreateBuilder(args);

// Agent identities and scopes live in verbhost.json next to the binary (or
// the working directory) — never in the repo's appsettings.json.
builder.Configuration.AddJsonFile("verbhost.json", optional: true, reloadOnChange: false);
builder.Configuration.AddJsonFile(
    Path.Combine(AppContext.BaseDirectory, "verbhost.json"), optional: true, reloadOnChange: false);

builder.Services.Configure<VerbhostOptions>(builder.Configuration.GetSection("Verbhost"));
builder.Services.AddSingleton<AuditLog>();
builder.Services.AddHttpContextAccessor();

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation
        {
            Name = "Verbhost",
            Version = "0.1.0",
        };
    })
    .WithHttpTransport()
    .WithTools<InfoTools>()
    .WithTools<HostTools>()
    .WithTools<DockerTools>();

var app = builder.Build();

app.UseMiddleware<TokenAuthMiddleware>();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok", server = "Verbhost" }));
app.MapMcp("/mcp");

app.Run();
return 0;
