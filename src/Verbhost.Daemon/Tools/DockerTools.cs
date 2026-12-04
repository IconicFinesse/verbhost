using System.ComponentModel;
using System.Net.Sockets;
using System.Text.Json;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;

namespace Verbhost.Daemon.Tools;

/// <summary>Docker verbs talk to the daemon over its unix socket — no
/// shell, no docker CLI. If the socket isn't there, the verb says so
/// plainly instead of failing.</summary>
[McpServerToolType]
public sealed class DockerTools(IHttpContextAccessor http, AuditLog audit)
    : ToolBase(http, audit)
{
    private const string SocketPath = "/var/run/docker.sock";

    [McpServerTool(Name = "docker_list")]
    [Description("List Docker containers: name, image, state, status. " +
                 "Read-only. Reports available=false when no Docker socket " +
                 "is present on the host.")]
    public Task<string> DockerList() => Run(
        "docker.list", "read", "docker.list",
        async () =>
        {
            if (!File.Exists(SocketPath))
            {
                return JsonSerializer.Serialize(new
                {
                    available = false,
                    reason = $"No Docker socket at {SocketPath}.",
                });
            }

            using var handler = new SocketsHttpHandler
            {
                ConnectCallback = async (_, cancellationToken) =>
                {
                    var socket = new Socket(
                        AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    await socket.ConnectAsync(
                        new UnixDomainSocketEndPoint(SocketPath), cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                },
            };
            using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };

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
                new { available = true, containers },
                new JsonSerializerOptions { WriteIndented = true });
        });
}
