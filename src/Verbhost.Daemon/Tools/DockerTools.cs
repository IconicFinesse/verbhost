using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;

namespace Verbhost.Daemon.Tools;

/// <summary>Docker verbs. Reads report available=false when the socket is
/// absent; actions fail loudly instead — a restart that silently didn't
/// happen is worse than an error. Every action verb takes dryRun: the
/// caller sees exactly what would happen, validated against the live
/// daemon, with nothing touched.</summary>
[McpServerToolType]
public sealed partial class DockerTools(IHttpContextAccessor http, AuditLog audit)
    : ToolBase(http, audit)
{
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9_.-]+$")]
    private static partial Regex ContainerNamePattern();

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [McpServerTool(Name = "docker_list")]
    [Description("List Docker containers: name, image, state, status. " +
                 "Read-only. Reports available=false when no Docker socket " +
                 "is present on the host.")]
    public Task<string> DockerList() => Run(
        "docker.list", "read", "docker.list",
        async () =>
        {
            if (!DockerApi.Available)
            {
                return JsonSerializer.Serialize(new
                {
                    available = false,
                    reason = $"No Docker socket at {DockerApi.SocketPath}.",
                });
            }

            using var client = DockerApi.CreateClient();
            var json = await client.GetStringAsync("/containers/json?all=1");
            using var doc = JsonDocument.Parse(json);

            var containers = doc.RootElement.EnumerateArray().Select(c => new
            {
                name = c.TryGetProperty("Names", out var names) && names.GetArrayLength() > 0
                    ? names[0].GetString()?.TrimStart('/')
                    : null,
                image = c.TryGetProperty("Image", out var img) ? img.GetString() : null,
                state = c.TryGetProperty("State", out var st) ? st.GetString() : null,
                status = c.TryGetProperty("Status", out var status) ? status.GetString() : null,
            }).ToArray();

            return JsonSerializer.Serialize(
                new { available = true, containers }, Indented);
        });

    [McpServerTool(Name = "docker_restart")]
    [Description("Restart one Docker container by name. With dryRun=true, " +
                 "validates the target against the live daemon and reports " +
                 "what would happen, changing nothing.")]
    public Task<string> DockerRestart(
        [Description("The container's exact name, as shown by docker_list.")] string container,
        [Description("Validate and report only; change nothing.")] bool dryRun = false) => Run(
        "docker.restart", "act", "docker.restart",
        async () =>
        {
            var target = await ResolveTarget(container);
            if (dryRun)
            {
                return JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "restart",
                    container = target.Name,
                    image = target.Image,
                    state = target.State,
                }, Indented);
            }

            using var client = DockerApi.CreateClient();
            using var response = await client.PostAsync(
                $"/containers/{target.Id}/restart?t=10", null);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                throw new McpException(
                    $"Docker refused the restart of '{target.Name}' " +
                    $"({(int)response.StatusCode}): {body.Trim()}");
            }

            using var inspect = await DockerApi.InspectAsync(client, target.Id);
            var state = inspect.RootElement.GetProperty("State");
            return JsonSerializer.Serialize(new
            {
                restarted = true,
                container = target.Name,
                state = state.TryGetProperty("Status", out var s) ? s.GetString() : null,
                startedAt = state.TryGetProperty("StartedAt", out var at) ? at.GetString() : null,
            }, Indented);
        },
        result => $"container={JsonField(result, "container")}");

    [McpServerTool(Name = "docker_pull")]
    [Description("Pull the latest image for one Docker container by name " +
                 "(the image the container was created from). Pulling does " +
                 "not recreate the container. With dryRun=true, validates " +
                 "and reports only.")]
    public Task<string> DockerPull(
        [Description("The container's exact name, as shown by docker_list.")] string container,
        [Description("Validate and report only; change nothing.")] bool dryRun = false) => Run(
        "docker.pull", "act", "docker.pull",
        async () =>
        {
            var target = await ResolveTarget(container);

            using var client = DockerApi.CreateClient();
            using var inspect = await DockerApi.InspectAsync(client, target.Id);
            var imageRef = inspect.RootElement.GetProperty("Config")
                .TryGetProperty("Image", out var img) ? img.GetString() ?? target.Image
                : target.Image;
            var (image, tag) = SplitImageRef(imageRef);

            if (dryRun)
            {
                return JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "pull",
                    container = target.Name,
                    image = imageRef,
                }, Indented);
            }

            var url = $"/images/create?fromImage={Uri.EscapeDataString(image)}" +
                      $"&tag={Uri.EscapeDataString(tag)}";
            using var response = await client.PostAsync(url, null);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                throw new McpException(
                    $"Docker refused the pull of '{imageRef}' " +
                    $"({(int)response.StatusCode}): {body.Trim()}");
            }

            // The pull streams line-delimited JSON progress; an error can
            // arrive mid-stream with a 200 status, so read to the end and
            // check every event.
            var events = 0;
            string? lastStatus = null;
            await using var stream = await response.Content.ReadAsStreamAsync();
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                events++;
                using var evt = JsonDocument.Parse(line);
                if (evt.RootElement.TryGetProperty("error", out var err))
                {
                    throw new McpException(
                        $"Pull of '{imageRef}' failed: {err.GetString()}");
                }
                if (evt.RootElement.TryGetProperty("status", out var st))
                    lastStatus = st.GetString();
            }

            return JsonSerializer.Serialize(new
            {
                pulled = true,
                container = target.Name,
                image = imageRef,
                events,
                lastStatus,
            }, Indented);
        },
        result => $"container={JsonField(result, "container")}");

    private async Task<DockerApi.ContainerRef> ResolveTarget(string container)
    {
        if (string.IsNullOrWhiteSpace(container) ||
            !ContainerNamePattern().IsMatch(container))
        {
            throw new McpException(
                $"'{container}' is not a valid container name.");
        }
        if (!DockerApi.Available)
            throw new McpException("Docker is not available on this host.");

        using var client = DockerApi.CreateClient();
        return await DockerApi.FindByNameAsync(client, container)
            ?? throw new McpException($"No container named '{container}'.");
    }

    /// <summary>Split an image reference into (name, tag), dropping any
    /// digest and defaulting the tag to "latest" — the shape the pull
    /// endpoint wants.</summary>
    private static (string Image, string Tag) SplitImageRef(string reference)
    {
        var name = reference.Split('@')[0];
        var lastSlash = name.LastIndexOf('/');
        var lastColon = name.LastIndexOf(':');
        return lastColon > lastSlash
            ? (name[..lastColon], name[(lastColon + 1)..])
            : (name, "latest");
    }
}
