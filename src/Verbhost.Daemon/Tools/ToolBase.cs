using System.Diagnostics;
using ModelContextProtocol;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Auth;

namespace Verbhost.Daemon.Tools;

/// <summary>Shared spine for every verb: resolve the calling identity,
/// enforce its scope, time the call, and write the audit entry — success,
/// denial, and failure alike. A verb body only contains the work itself.</summary>
public abstract class ToolBase(IHttpContextAccessor http, AuditLog audit)
{
    protected AgentIdentity Agent =>
        (http.HttpContext is { } ctx && TokenAuthMiddleware.Current(ctx) is { } identity)
            ? identity
            : throw new McpException("Unauthenticated: no Verbhost identity on this request.");

    protected async Task<string> Run(
        string verb, string tier, string scope, Func<Task<string>> body)
    {
        var agent = Agent;
        var sw = Stopwatch.StartNew();
        try
        {
            if (!agent.HasScope(scope))
            {
                audit.Write(new AuditEntry(
                    DateTimeOffset.UtcNow, agent.Id, verb, tier, false,
                    sw.ElapsedMilliseconds, $"denied: missing scope {scope}"));
                throw new McpException(
                    $"Forbidden: identity '{agent.Id}' lacks scope '{scope}'.");
            }

            var result = await body();
            audit.Write(new AuditEntry(
                DateTimeOffset.UtcNow, agent.Id, verb, tier, true,
                sw.ElapsedMilliseconds, null));
            return result;
        }
        catch (McpException)
        {
            throw;
        }
        catch (Exception ex)
        {
            audit.Write(new AuditEntry(
                DateTimeOffset.UtcNow, agent.Id, verb, tier, false,
                sw.ElapsedMilliseconds, $"error: {ex.GetType().Name}: {ex.Message}"));
            throw new McpException($"{verb} failed: {ex.Message}");
        }
    }
}
