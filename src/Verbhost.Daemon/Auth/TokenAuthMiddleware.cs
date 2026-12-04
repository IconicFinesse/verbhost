using System.Security.Cryptography;
using System.Text;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Auth;

/// <summary>Bearer-token auth for the MCP endpoint. Agents present
/// "Authorization: Bearer &lt;token&gt;"; the server stores only SHA-256
/// hashes and compares them in constant time. Identities come from the
/// live ConfigStore, so webUI changes (grants, disables, rotation) apply
/// on the next request. Everything under /mcp requires a known, enabled
/// identity — there is no anonymous mode — and the global pause switch
/// refuses everyone while it is on.</summary>
public sealed class TokenAuthMiddleware(RequestDelegate next, ConfigStore store)
{
    public const string ContextKey = "verbhost.agent";

    public static AgentIdentity? Current(HttpContext context) =>
        context.Items[ContextKey] as AgentIdentity;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/mcp"))
        {
            await next(context);
            return;
        }

        if (store.Current.Admin.Paused)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """{"error":"paused","detail":"Verbhost is paused by the admin. All agent calls are refused until it is resumed."}""");
            return;
        }

        var identity = Authenticate(context.Request);
        if (identity is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                """{"error":"unauthorized","detail":"A valid Verbhost bearer token is required."}""");
            return;
        }

        context.Items[ContextKey] = identity;
        await next(context);
    }

    private AgentIdentity? Authenticate(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;

        var presented = header["Bearer ".Length..].Trim();
        if (presented.Length == 0)
            return null;

        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));

        foreach (var agent in store.Current.Agents)
        {
            if (agent.Disabled)
                continue;

            byte[] knownHash;
            try
            {
                knownHash = Convert.FromHexString(agent.TokenSha256);
            }
            catch (FormatException)
            {
                continue; // A malformed config entry must never authenticate.
            }

            if (CryptographicOperations.FixedTimeEquals(presentedHash, knownHash))
            {
                return new AgentIdentity(
                    agent.Id,
                    new HashSet<string>(agent.Scopes, StringComparer.OrdinalIgnoreCase),
                    agent.AllowedRoots);
            }
        }

        return null;
    }
}
