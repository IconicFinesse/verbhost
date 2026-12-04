using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Tools;

/// <summary>systemd.restart — the narrowest door in the house. A unit may
/// be restarted only if it is named in the config allow-list, and the
/// restart itself is authorized by a polkit rule granting the daemon's
/// user restart — only restart, only those units (both must agree).
/// Sudo is not used: the daemon runs with NoNewPrivileges, which forbids
/// sudo outright, and polkit is the mechanism built for exactly this.
/// Everything else — every other unit, every other systemctl verb —
/// does not exist here.</summary>
[McpServerToolType]
public sealed class SystemdTools(
    IHttpContextAccessor http, AuditLog audit, ConfigStore store)
    : ToolBase(http, audit)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [McpServerTool(Name = "systemd_restart")]
    [Description("Restart one systemd unit from the host's allow-list. " +
                 "Units not on the list are refused outright. With " +
                 "dryRun=true, reports the unit's state, changing nothing.")]
    public Task<string> SystemdRestart(
        [Description("The full unit name, e.g. some-service.service.")] string unit,
        [Description("Validate and report only; change nothing.")] bool dryRun = false) => Run(
        "systemd.restart", "act", "systemd.restart",
        async () =>
        {
            var allowed = store.Current.Systemd.AllowedUnits;
            if (!allowed.Contains(unit, StringComparer.Ordinal))
            {
                throw new McpException(
                    $"'{unit}' is not on the systemd allow-list " +
                    $"({(allowed.Length == 0 ? "the list is empty" : string.Join(", ", allowed))}).");
            }

            if (dryRun)
            {
                var probe = await Show(unit);
                return JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "restart",
                    unit,
                    loadState = probe.LoadState,
                    activeState = probe.ActiveState,
                }, Indented);
            }

            var result = await Proc.RunAsync(
                "systemctl", ["restart", unit],
                null, TimeSpan.FromSeconds(60));
            if (result.ExitCode != 0)
            {
                throw new McpException(
                    $"Restarting '{unit}' failed: {Proc.Tail(result.StdErr + result.StdOut)}");
            }

            var after = await Show(unit);
            return JsonSerializer.Serialize(new
            {
                restarted = true,
                unit,
                activeState = after.ActiveState,
                activeSince = after.ActiveEnterTimestamp,
            }, Indented);
        },
        result => $"unit={JsonField(result, "unit")}");

    private static async Task<(string? LoadState, string? ActiveState, string? ActiveEnterTimestamp)> Show(
        string unit)
    {
        var result = await Proc.RunAsync(
            "systemctl",
            ["show", unit, "--property=LoadState,ActiveState,ActiveEnterTimestamp", "--no-pager"],
            null, TimeSpan.FromSeconds(15));
        string? load = null, active = null, since = null;
        foreach (var line in result.StdOut.Split('\n'))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var value = line[(eq + 1)..].Trim();
            switch (line[..eq])
            {
                case "LoadState": load = value; break;
                case "ActiveState": active = value; break;
                case "ActiveEnterTimestamp": since = value; break;
            }
        }
        return (load, active, since);
    }
}
