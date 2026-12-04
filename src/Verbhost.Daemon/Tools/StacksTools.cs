using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Config;

namespace Verbhost.Daemon.Tools;

/// <summary>Compose stack verbs. A stack is a directory under the stacks
/// root holding a compose file; the name must be a plain slug and must
/// resolve to a discovered stack — there is no way to address anything
/// else. The daemon runs `docker compose` with a fixed argv (never a
/// shell), and dry-run proves the stack parses via `config --services`.</summary>
[McpServerToolType]
public sealed partial class StacksTools(
    IHttpContextAccessor http, AuditLog audit, IOptions<VerbhostOptions> options)
    : ToolBase(http, audit)
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex StackNamePattern();

    private static readonly string[] ComposeFileNames =
        ["compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml"];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [McpServerTool(Name = "stacks_up")]
    [Description("Bring a compose stack up (docker compose up -d) by stack " +
                 "name. With dryRun=true, parses the stack and lists its " +
                 "services, changing nothing.")]
    public Task<string> StacksUp(
        [Description("The stack's directory name under the stacks root.")] string stack,
        [Description("Validate and report only; change nothing.")] bool dryRun = false) =>
        RunStack(stack, up: true, dryRun);

    [McpServerTool(Name = "stacks_down")]
    [Description("Bring a compose stack down (docker compose down) by stack " +
                 "name. With dryRun=true, parses the stack and lists its " +
                 "services, changing nothing.")]
    public Task<string> StacksDown(
        [Description("The stack's directory name under the stacks root.")] string stack,
        [Description("Validate and report only; change nothing.")] bool dryRun = false) =>
        RunStack(stack, up: false, dryRun);

    private Task<string> RunStack(string stack, bool up, bool dryRun) => Run(
        up ? "stacks.up" : "stacks.down", "act", up ? "stacks.up" : "stacks.down",
        async () =>
        {
            var (dir, file) = ResolveStack(stack);

            if (dryRun)
            {
                var probe = await Proc.RunAsync(
                    "docker", ["compose", "-f", file, "config", "--services"],
                    dir, TimeSpan.FromSeconds(30));
                if (probe.ExitCode != 0)
                {
                    throw new McpException(
                        $"Stack '{stack}' does not parse: {Proc.Tail(probe.StdErr)}");
                }
                var services = probe.StdOut
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = up ? "up" : "down",
                    stack,
                    services,
                }, Indented);
            }

            var args = up
                ? new[] { "compose", "-f", file, "up", "-d" }
                : new[] { "compose", "-f", file, "down" };
            var result = await Proc.RunAsync(
                "docker", args, dir, TimeSpan.FromSeconds(180));
            if (result.ExitCode != 0)
            {
                throw new McpException(
                    $"docker compose {(up ? "up" : "down")} for '{stack}' failed: " +
                    Proc.Tail(result.StdErr + result.StdOut));
            }

            return JsonSerializer.Serialize(new
            {
                stack,
                action = up ? "up" : "down",
                done = true,
                output = Proc.Tail(result.StdErr + result.StdOut, 800),
            }, Indented);
        },
        result => $"stack={JsonField(result, "stack")}");

    private (string Dir, string File) ResolveStack(string stack) =>
        ResolveStack(options.Value.StacksRoot, stack);

    /// <summary>Static form so the gated executor resolves stacks with
    /// the same rules at execution time.</summary>
    internal static (string Dir, string File) ResolveStack(string root, string stack)
    {
        if (string.IsNullOrWhiteSpace(stack) || !StackNamePattern().IsMatch(stack))
            throw new McpException($"'{stack}' is not a valid stack name.");

        var dir = Path.Combine(root, stack);
        if (!Directory.Exists(dir))
            throw new McpException($"No stack named '{stack}' under {root}.");

        foreach (var name in ComposeFileNames)
        {
            var file = Path.Combine(dir, name);
            if (File.Exists(file))
                return (dir, file);
        }
        throw new McpException($"Stack '{stack}' has no compose file.");
    }
}
