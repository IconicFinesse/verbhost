namespace Verbhost.Daemon.Auth;

/// <summary>The authenticated harness behind the current request.</summary>
public sealed record AgentIdentity(
    string Id,
    IReadOnlySet<string> Scopes,
    IReadOnlyList<string> AllowedRoots)
{
    public bool HasScope(string scope) =>
        Scopes.Contains("*") || Scopes.Contains(scope);
}
