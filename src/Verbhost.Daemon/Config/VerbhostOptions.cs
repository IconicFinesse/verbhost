namespace Verbhost.Daemon.Config;

/// <summary>One harness identity. Identities are per HARNESS (Brauk's call,
/// 2026-12-03): one token and one scope set for the whole harness, no matter
/// how many bots or profiles live inside it.</summary>
public sealed class AgentOptions
{
    public string Id { get; set; } = "";

    /// <summary>SHA-256 hex of the agent's bearer token. The plaintext token
    /// is never stored on the server — agents hold it, we hold the hash.</summary>
    public string TokenSha256 { get; set; } = "";

    /// <summary>Verb scopes this identity may call, e.g. "host.status".
    /// "*" grants every scope (break-glass identities only).</summary>
    public string[] Scopes { get; set; } = [];

    /// <summary>Filesystem roots this identity may touch with file verbs.
    /// Enforced by the file verbs themselves; empty means no file access.</summary>
    public string[] AllowedRoots { get; set; } = [];
}

public sealed class VerbhostOptions
{
    /// <summary>Where Verbhost keeps its state (audit log lives here).
    /// Relative paths resolve against the app's base directory.</summary>
    public string DataDir { get; set; } = "data";

    public List<AgentOptions> Agents { get; set; } = [];
}
