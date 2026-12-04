using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;

namespace Verbhost.Daemon.Tools;

[McpServerToolType]
public sealed class HostTools(IHttpContextAccessor http, AuditLog audit)
    : ToolBase(http, audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "host_status")]
    [Description("Overall host health at a glance: uptime, load averages, " +
                 "memory, root filesystem usage, CPU count, OS. Read-only.")]
    public Task<string> HostStatus() => Run(
        "host.status", "read", "host.status",
        () =>
        {
            var uptimeSeconds = ReadFirstToken("/proc/uptime") is { } u
                ? double.Parse(u, CultureInfo.InvariantCulture)
                : 0;

            var load = (ReadFirstLine("/proc/loadavg") ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(3)
                .Select(s => double.Parse(s, CultureInfo.InvariantCulture))
                .ToArray();

            var mem = ParseMemInfo();

            var root = new DriveInfo("/");
            var payload = new
            {
                machine = Environment.MachineName,
                os = RuntimeInformation.OSDescription,
                processors = Environment.ProcessorCount,
                uptime = TimeSpan.FromSeconds(uptimeSeconds).ToString("d\\.hh\\:mm\\:ss"),
                load1 = load.ElementAtOrDefault(0),
                load5 = load.ElementAtOrDefault(1),
                load15 = load.ElementAtOrDefault(2),
                memTotalKb = mem.GetValueOrDefault("MemTotal"),
                memAvailableKb = mem.GetValueOrDefault("MemAvailable"),
                rootTotalGb = Math.Round(root.TotalSize / 1e9, 1),
                rootFreeGb = Math.Round(root.AvailableFreeSpace / 1e9, 1),
            };
            return Task.FromResult(JsonSerializer.Serialize(payload, JsonOpts));
        });

    [McpServerTool(Name = "host_disks")]
    [Description("All mounted filesystems: mount point, format, total and " +
                 "free space. Read-only.")]
    public Task<string> HostDisks() => Run(
        "host.disks", "read", "host.disks",
        () =>
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .Select(d => new
                {
                    mount = d.Name,
                    format = d.DriveFormat,
                    type = d.DriveType.ToString(),
                    totalGb = Math.Round(d.TotalSize / 1e9, 1),
                    freeGb = Math.Round(d.AvailableFreeSpace / 1e9, 1),
                    freePercent = d.TotalSize == 0
                        ? 0
                        : Math.Round(100.0 * d.AvailableFreeSpace / d.TotalSize, 1),
                })
                .ToArray();
            return Task.FromResult(JsonSerializer.Serialize(new { drives }, JsonOpts));
        });

    private static string? ReadFirstLine(string path) =>
        File.Exists(path) ? File.ReadLines(path).FirstOrDefault() : null;

    private static string? ReadFirstToken(string path) =>
        ReadFirstLine(path)?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

    private static Dictionary<string, long> ParseMemInfo()
    {
        var result = new Dictionary<string, long>();
        if (!File.Exists("/proc/meminfo"))
            return result;

        foreach (var line in File.ReadLines("/proc/meminfo"))
        {
            var parts = line.Split(':', 2);
            if (parts.Length != 2)
                continue;
            var number = parts[1].Trim().Split(' ')[0];
            if (long.TryParse(number, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var value))
                result[parts[0].Trim()] = value;
        }
        return result;
    }
}
