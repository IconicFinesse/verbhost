using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Verbhost.Daemon.Config;

namespace Verbhost.Daemon.Auth;

/// <summary>Bearer-token auth for the MCP endpoint. Agents present
/// "Authorization: Bearer &lt;token&gt;"; the server stores only SHA-256
/// hashes and compares them in constant time. Everything under /mcp
/// requires a known identity — there is no anonymous mode.</summary>
public sealed class TokenAuthMiddleware(
    RequestDelegate next,
    IOptions<VerbhostOptions> options)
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

        foreach (var agent in options.Value.Agents)
        {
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
