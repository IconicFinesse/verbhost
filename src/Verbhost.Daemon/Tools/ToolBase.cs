using System.Diagnostics;
using System.Text.Json;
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
        string verb, string tier, string scope, Func<Task<string>> body) =>
        await Run(verb, tier, scope, body, null);

    /// <summary>detailOf extracts the audit detail (the container, the
    /// path — what the call acted on) from the verb's result. An audit log
    /// that can't say WHAT was restarted or written is only half a log.</summary>
    protected async Task<string> Run(
        string verb, string tier, string scope, Func<Task<string>> body,
        Func<string, string?>? detailOf)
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
                sw.ElapsedMilliseconds, detailOf?.Invoke(result)));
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

    /// <summary>Pull one string field out of a verb's JSON result — used
    /// to build audit details without coupling the spine to each verb.</summary>
    protected static string? JsonField(string json, string field)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(field, out var v)
                ? v.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
