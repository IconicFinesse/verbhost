using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;

namespace Verbhost.Daemon.Tools;

[McpServerToolType]
public sealed class InfoTools(IHttpContextAccessor http, AuditLog audit)
    : ToolBase(http, audit)
{
    [McpServerTool(Name = "verbhost_info")]
    [Description("Who am I talking to? Returns the Verbhost server version, " +
                 "your authenticated identity, and the scopes you hold.")]
    public Task<string> VerbhostInfo() => Run(
        "verbhost.info", "read", "verbhost.info",
        () =>
        {
            var payload = new
            {
                server = "Verbhost",
                version = typeof(InfoTools).Assembly.GetName().Version?.ToString() ?? "0.0.0",
                agent = Agent.Id,
                scopes = Agent.Scopes.OrderBy(s => s).ToArray(),
                serverTimeUtc = DateTimeOffset.UtcNow,
            };
            return Task.FromResult(JsonSerializer.Serialize(payload,
                new JsonSerializerOptions { WriteIndented = true }));
        });
}
