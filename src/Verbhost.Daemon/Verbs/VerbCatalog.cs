namespace Verbhost.Daemon.Verbs;

public sealed record VerbInfo(
    string Name, string Scope, string Tier, string Description, bool Planned);

/// <summary>The verb catalog: every verb Verbhost knows about, live ones
/// and the roadmap. The webUI's matrix and catalog page render from this
/// list, and it is the checklist the phased build works through.</summary>
public static class VerbCatalog
{
    public static readonly IReadOnlyList<VerbInfo> All =
    [
        new("verbhost.info", "verbhost.info", "read",
            "Server version, your identity, your scopes.", false),
        new("host.status", "host.status", "read",
            "Uptime, load, memory, root filesystem, OS.", false),
        new("host.disks", "host.disks", "read",
            "Mounted filesystems with total/free space.", false),
        new("docker.list", "docker.list", "read",
            "Containers: name, image, state, status.", false),

        new("docker.pull", "docker.pull", "act",
            "Pull an image for a named container's service.", false),
        new("docker.restart", "docker.restart", "act",
            "Restart one named container.", false),
        new("systemd.restart", "systemd.restart", "act",
            "Restart one named, allow-listed systemd unit.", false),
        new("stacks.up", "stacks.up", "act",
            "Bring a named compose stack up.", false),
        new("stacks.down", "stacks.down", "act",
            "Bring a named compose stack down.", false),
        new("files.write", "files.write", "act",
            "Write a file inside the identity's allowed roots.", false),

        new("media.restart", "media.restart", "gated",
            "Restart a media-critical service (Jellyfin and kin) — approval required.", false),
        new("stacks.recreate", "stacks.recreate", "gated",
            "Recreate a stack's containers — approval required.", false),
        new("files.delete", "files.delete", "gated",
            "Delete a file inside the identity's allowed roots — approval required.", false),
        new("approvals.status", "approvals.status", "gated",
            "Poll one of your approval requests; the first poll after approval executes it.", false),
    ];

    public static IReadOnlyList<VerbInfo> Live => All.Where(v => !v.Planned).ToList();

    /// <summary>Scopes an admin can grant today (the live verbs' scopes).</summary>
    public static IReadOnlyList<string> LiveScopes =>
        Live.Select(v => v.Scope).Distinct().OrderBy(s => s).ToList();
}
