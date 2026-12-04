using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Tools;

/// <summary>The gated verbs: actions consequential enough that a human
/// decides. A call validates the request, files an approval in the
/// webUI queue, and returns a pending handle immediately — it never
/// blocks and the action never runs inside the call. Brauk approves or
/// denies in the webUI; the action executes exactly once when the agent
/// next polls approvals_status. Approvals never expire by default.</summary>
[McpServerToolType]
public sealed partial class GatedTools(
    IHttpContextAccessor http, AuditLog audit,
    ApprovalStore approvals, ConfigStore store)
    : ToolBase(http, audit)
{
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9_.-]+$")]
    private static partial Regex ContainerNamePattern();

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [McpServerTool(Name = "media_restart")]
    [Description("GATED: restart a media-critical container (e.g. Jellyfin). " +
                 "Files an approval request and returns a pending handle; the " +
                 "restart runs only after Brauk approves in the webUI and you " +
                 "poll approvals_status. With dryRun=true, validates only.")]
    public Task<string> MediaRestart(
        [Description("The media container's exact name.")] string container,
        [Description("Validate and report only; file no approval.")] bool dryRun = false) => Run(
        "media.restart", "gated", "media.restart",
        async () =>
        {
            if (string.IsNullOrWhiteSpace(container) || !ContainerNamePattern().IsMatch(container))
                throw new McpException($"'{container}' is not a valid container name.");
            if (!store.Current.Media.Containers.Contains(container, StringComparer.Ordinal))
            {
                throw new McpException(
                    $"'{container}' is not a media container " +
                    $"({string.Join(", ", store.Current.Media.Containers)}).");
            }
            if (!DockerApi.Available)
                throw new McpException("Docker is not reachable on this host.");
            using var client = DockerApi.CreateClient();
            var target = await DockerApi.FindByNameAsync(client, container)
                ?? throw new McpException($"No container named '{container}'.");

            if (dryRun)
            {
                return JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "restart",
                    container = target.Name,
                    state = target.State,
                    gated = true,
                }, Indented);
            }

            var record = approvals.Enqueue(
                Agent.Id, "media.restart", container,
                $"Restart media container {container}");
            return Pending(record.Id, record.Verb, record.ArgsSummary);
        },
        result => $"approval={JsonField(result, "approvalId")}");

    [McpServerTool(Name = "stacks_recreate")]
    [Description("GATED: recreate a compose stack (up -d --force-recreate). " +
                 "Files an approval request and returns a pending handle. " +
                 "With dryRun=true, validates only.")]
    public Task<string> StacksRecreate(
        [Description("The stack's directory name under the stacks root.")] string stack,
        [Description("Validate and report only; file no approval.")] bool dryRun = false) => Run(
        "stacks.recreate", "gated", "stacks.recreate",
        async () =>
        {
            var (dir, file) = StacksTools.ResolveStack(store.Current.StacksRoot, stack);
            var probe = await Proc.RunAsync(
                "docker", ["compose", "-f", file, "config", "--services"],
                dir, TimeSpan.FromSeconds(30));
            if (probe.ExitCode != 0)
            {
                throw new McpException(
                    $"Stack '{stack}' does not parse: {Proc.Tail(probe.StdErr)}");
            }

            if (dryRun)
            {
                return JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "recreate",
                    stack,
                    gated = true,
                }, Indented);
            }

            var record = approvals.Enqueue(
                Agent.Id, "stacks.recreate", stack,
                $"Recreate stack {stack} (compose up --force-recreate)");
            return Pending(record.Id, record.Verb, record.ArgsSummary);
        },
        result => $"approval={JsonField(result, "approvalId")}");

    [McpServerTool(Name = "files_delete")]
    [Description("GATED: delete a file inside your identity's allowed roots. " +
                 "Files an approval request and returns a pending handle. " +
                 "With dryRun=true, validates only.")]
    public Task<string> FilesDelete(
        [Description("Absolute path of the file to delete.")] string path,
        [Description("Validate and report only; file no approval.")] bool dryRun = false) => Run(
        "files.delete", "gated", "files.delete",
        () =>
        {
            var resolved = FilesTools.ResolveInsideRoots(Agent.AllowedRoots, Agent.Id, path);
            if (Directory.Exists(resolved))
                throw new McpException($"'{path}' is a directory; files.delete removes files only.");
            if (!File.Exists(resolved))
                throw new McpException($"No file at '{path}'.");

            if (dryRun)
            {
                return Task.FromResult(JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "delete",
                    path = resolved,
                    bytes = new FileInfo(resolved).Length,
                    gated = true,
                }, Indented));
            }

            var record = approvals.Enqueue(
                Agent.Id, "files.delete", resolved,
                $"Delete file {resolved}");
            return Task.FromResult(Pending(record.Id, record.Verb, record.ArgsSummary));
        },
        result => $"approval={JsonField(result, "approvalId")}");

    private static string Pending(string id, string verb, string summary) =>
        JsonSerializer.Serialize(new
        {
            status = "pending",
            approvalId = id,
            verb,
            summary,
            note = "Filed in the Verbhost webUI approvals queue. Nothing has " +
                   "run. Poll approvals_status with this id to learn the " +
                   "decision and, once approved, to execute and collect the result.",
        }, Indented);
}
