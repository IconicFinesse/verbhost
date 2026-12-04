using System.Net.Sockets;
using System.Text.Json;

namespace Verbhost.Daemon.Tools;

/// <summary>The Docker Engine API over its unix socket — the one channel
/// every docker verb uses. No shell, no docker CLI: named endpoints with
/// validated inputs, exactly like the verb surface itself.</summary>
internal static class DockerApi
{
    public const string SocketPath = "/var/run/docker.sock";

    public static bool Available => File.Exists(SocketPath);

    public static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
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
        return new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
    }

    public sealed record ContainerRef(string Id, string Name, string Image, string State);

    /// <summary>Resolve a container by its exact name (the name agents
    /// know from docker.list). Returns null when no such container exists.</summary>
    public static async Task<ContainerRef?> FindByNameAsync(HttpClient client, string name)
    {
        var json = await client.GetStringAsync("/containers/json?all=1");
        using var doc = JsonDocument.Parse(json);
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            if (!c.TryGetProperty("Names", out var names))
                continue;
            foreach (var n in names.EnumerateArray())
            {
                if (!string.Equals(n.GetString()?.TrimStart('/'), name,
                        StringComparison.Ordinal))
                    continue;
                return new ContainerRef(
                    c.TryGetProperty("Id", out var id) ? id.GetString() ?? "" : "",
                    name,
                    c.TryGetProperty("Image", out var img) ? img.GetString() ?? "" : "",
                    c.TryGetProperty("State", out var st) ? st.GetString() ?? "" : "");
            }
        }
        return null;
    }

    public static async Task<JsonDocument> InspectAsync(HttpClient client, string id)
    {
        var json = await client.GetStringAsync($"/containers/{id}/json");
        return JsonDocument.Parse(json);
    }
}
