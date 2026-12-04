using System.Text.Json;
using ModelContextProtocol;
using Verbhost.Daemon.Auth;
using Verbhost.Daemon.Config;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Tools;

/// <summary>Executes an approved gated request — exactly once, on the
/// first approvals_status poll after approval. Every target is
/// RE-validated at execution time (fences, allow-lists, existence):
/// an approval blesses a described action, and the world must still
/// match the description when the action finally runs.</summary>
internal static class GatedExecutor
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static async Task<string> ExecuteAsync(
        VerbhostOptions config, AgentIdentity agent, ApprovalRecord record)
    {
        return record.Verb switch
        {
            "media.restart" => await RestartMediaAsync(config, record.Argument),
            "stacks.recreate" => await RecreateStackAsync(config, record.Argument),
            "files.delete" => DeleteFile(agent, record.Argument),
            _ => throw new McpException($"No executor for gated verb '{record.Verb}'."),
        };
    }

    private static async Task<string> RestartMediaAsync(VerbhostOptions config, string container)
    {
        if (!config.Media.Containers.Contains(container, StringComparer.Ordinal))
            throw new McpException($"'{container}' is no longer a media container.");
        if (!DockerApi.Available)
            throw new McpException("Docker is not reachable on this host.");

        using var client = DockerApi.CreateClient();
        var target = await DockerApi.FindByNameAsync(client, container)
            ?? throw new McpException($"No container named '{container}'.");

        using var response = await client.PostAsync(
            $"/containers/{target.Id}/restart", new StringContent(""));
        if (!response.IsSuccessStatusCode)
        {
            throw new McpException(
                $"Docker refused the restart of '{container}' (HTTP {(int)response.StatusCode}).");
        }

        using var inspect = await DockerApi.InspectAsync(client, target.Id);
        var state = inspect.RootElement.GetProperty("State");
        return JsonSerializer.Serialize(new
        {
            restarted = true,
            container = target.Name,
            state = state.TryGetProperty("Status", out var s) ? s.GetString() : null,
        }, Indented);
    }

    private static async Task<string> RecreateStackAsync(VerbhostOptions config, string stack)
    {
        var (dir, file) = StacksTools.ResolveStack(config.StacksRoot, stack);
        var result = await Proc.RunAsync(
            "docker", ["compose", "-f", file, "up", "-d", "--force-recreate"],
            dir, TimeSpan.FromSeconds(180));
        if (result.ExitCode != 0)
        {
            throw new McpException(
                $"Recreating stack '{stack}' failed: {Proc.Tail(result.StdErr + result.StdOut)}");
        }
        return JsonSerializer.Serialize(new
        {
            recreated = true,
            stack,
            output = Proc.Tail(result.StdErr + result.StdOut, 800),
        }, Indented);
    }

    private static string DeleteFile(AgentIdentity agent, string path)
    {
        var resolved = FilesTools.ResolveInsideRoots(agent.AllowedRoots, agent.Id, path);
        if (Directory.Exists(resolved))
            throw new McpException($"'{path}' is a directory; files.delete removes files only.");
        if (!File.Exists(resolved))
            throw new McpException($"'{path}' no longer exists.");
        File.Delete(resolved);
        return JsonSerializer.Serialize(new
        {
            deleted = true,
            path = resolved,
        }, Indented);
    }
}
