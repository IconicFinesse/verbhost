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

    /// <summary>Per-agent kill switch: a disabled identity is refused at
    /// the door, exactly as if its token were unknown.</summary>
    public bool Disabled { get; set; }
}

/// <summary>The webUI's side of the house: Brauk's admin credential (a hash,
/// never the password) and the global pause switch.</summary>
public sealed class AdminOptions
{
    public string? PasswordSha256 { get; set; }

    /// <summary>Global kill switch: while paused, every agent call is
    /// refused. The webUI itself stays up so the pause can be lifted.</summary>
    public bool Paused { get; set; }
}

public sealed class VerbhostOptions
{
    /// <summary>Where Verbhost keeps its state (audit log lives here).
    /// Relative paths resolve against the app's base directory.</summary>
    public string DataDir { get; set; } = "data";

    /// <summary>The MCP endpoint's port. The webUI lives on its own port —
    /// the split is deliberate, so the two can be firewalled independently.</summary>
    public int McpPort { get; set; } = 8730;
    public int UiPort { get; set; } = 8731;

    /// <summary>Where compose stacks live; stacks.* verbs discover stack
    /// names from this directory and can address nothing outside it.</summary>
    public string StacksRoot { get; set; } = "/srv/stacks";

    public List<AgentOptions> Agents { get; set; } = [];
    public AdminOptions Admin { get; set; } = new();
    public SystemdOptions Systemd { get; set; } = new();
    public MediaOptions Media { get; set; } = new();
}

/// <summary>The media-critical containers: the only ones the gated
/// media.restart verb may touch, and only with Brauk's approval.</summary>
public sealed class MediaOptions
{
    public string[] Containers { get; set; } = ["jellyfin"];
}

/// <summary>The systemd allow-list: the ONLY units systemd.restart may
/// touch. The list is intent; enforcement is doubled by a polkit rule
/// (/etc/polkit-1/rules.d/49-verbhost.rules) granting the daemon's user
/// restart — only restart — on exactly the named units. Both must agree
/// before a restart can happen.</summary>
public sealed class SystemdOptions
{
    public string[] AllowedUnits { get; set; } = [];
}

/// <summary>The on-disk shape of verbhost.json: everything under one
/// "Verbhost" section, same as appsettings.</summary>
public sealed class VerbhostFile
{
    public VerbhostOptions Verbhost { get; set; } = new();
}
