using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Verbhost.Daemon.Client;

/// <summary>
/// Built-in conformance check:
///   verbhost --client-test &lt;endpoint&gt; &lt;tokenFile&gt; [limitedTokenFile]
/// Connects to a running Verbhost exactly the way an agent harness would —
/// the official SDK client, a bearer token, streamable HTTP — and exercises
/// the happy paths and the refusal paths. Exit code = failed check count.
/// This is how Verbhost gets tested without touching a real agent: the test
/// client stands where an agent will stand, on the finished surface.
/// </summary>
public static class ClientTest
{
    private static int _failures;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine(
                "usage: verbhost --client-test <endpoint> <tokenFile> [limitedTokenFile]");
            return 2;
        }

        var endpoint = new Uri(args[0]);
        var token = (await File.ReadAllTextAsync(args[1])).Trim();
        var limitedToken = args.Length >= 3
            ? (await File.ReadAllTextAsync(args[2])).Trim()
            : null;

        Console.WriteLine($"Verbhost client test against {endpoint}");

        await Check("no token is refused (401)", async () =>
        {
            try
            {
                await using var anon = await Connect(endpoint, null);
                return (false, "anonymous initialize unexpectedly succeeded");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                return (true, "401 as expected");
            }
        });

        await Check("bad token is refused (401)", async () =>
        {
            try
            {
                await using var bad = await Connect(endpoint, "not-a-real-token");
                return (false, "bad-token initialize unexpectedly succeeded");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                return (true, "401 as expected");
            }
        });

        McpClient? client = null;
        await Check("connect with token", async () =>
        {
            client = await Connect(endpoint, token);
            return (true, "session established");
        });
        if (client is null)
        {
            Console.WriteLine($"{_failures} CHECK(S) FAILED");
            return _failures;
        }
        await using var session = client;

        await Check("tools/list returns the verb set", async () =>
        {
            var tools = await client.ListToolsAsync();
            var names = tools.Select(t => t.Name).OrderBy(n => n).ToArray();
            var expected = new[]
            {
                "approvals_status", "docker_list", "docker_pull", "docker_restart",
                "files_delete", "files_write", "host_disks", "host_status",
                "media_restart", "stacks_down", "stacks_recreate", "stacks_up",
                "systemd_restart", "verbhost_info",
            };
            return (names.SequenceEqual(expected), string.Join(", ", names));
        });

        await Check("verbhost_info identifies the caller", async () =>
        {
            var text = await CallText(client, "verbhost_info");
            using var doc = JsonDocument.Parse(text);
            var agent = doc.RootElement.GetProperty("agent").GetString();
            return (!string.IsNullOrEmpty(agent), $"agent={agent}");
        });

        await Check("host_status returns the host", async () =>
        {
            var text = await CallText(client, "host_status");
            using var doc = JsonDocument.Parse(text);
            var machine = doc.RootElement.GetProperty("machine").GetString();
            return (!string.IsNullOrEmpty(machine), $"machine={machine}");
        });

        await Check("host_disks returns drives", async () =>
        {
            var text = await CallText(client, "host_disks");
            using var doc = JsonDocument.Parse(text);
            var count = doc.RootElement.GetProperty("drives").GetArrayLength();
            return (count > 0, $"{count} drive(s)");
        });

        await Check("docker_list answers (available flag present)", async () =>
        {
            var text = await CallText(client, "docker_list");
            using var doc = JsonDocument.Parse(text);
            var available = doc.RootElement.GetProperty("available").GetBoolean();
            return (true, $"available={available}");
        });

        // Action verbs exercise the throwaway fixture container
        // "verbhost-test" (an alpine sleeper) — never a real service.
        await Check("docker_restart dry-run validates the fixture", async () =>
        {
            var text = await CallText(client, "docker_restart",
                new Dictionary<string, object?>
                { ["container"] = "verbhost-test", ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("dryRun").GetBoolean(),
                $"container={doc.RootElement.GetProperty("container").GetString()}");
        });

        await Check("docker_restart restarts the fixture", async () =>
        {
            var text = await CallText(client, "docker_restart",
                new Dictionary<string, object?> { ["container"] = "verbhost-test" });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("restarted").GetBoolean(),
                $"state={doc.RootElement.GetProperty("state").GetString()}");
        });

        await Check("docker_pull dry-run validates the fixture", async () =>
        {
            var text = await CallText(client, "docker_pull",
                new Dictionary<string, object?>
                { ["container"] = "verbhost-test", ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("dryRun").GetBoolean(),
                $"image={doc.RootElement.GetProperty("image").GetString()}");
        });

        await Check("docker_pull pulls the fixture image", async () =>
        {
            var text = await CallText(client, "docker_pull",
                new Dictionary<string, object?> { ["container"] = "verbhost-test" });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("pulled").GetBoolean(),
                $"image={doc.RootElement.GetProperty("image").GetString()}");
        });

        // File verbs work inside the test area
        // (/home/verbhost/data/test-area — nell's one allowed root) and
        // refuse every way out of the fence: plain outside, "..", symlink.
        const string testFile = "/home/verbhost/data/test-area/client-test.txt";
        const string payload = "verbhost client test\n";
        var payloadHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

        await Check("files_write dry-run inside the root", async () =>
        {
            var text = await CallText(client, "files_write",
                new Dictionary<string, object?>
                { ["path"] = testFile, ["content"] = payload, ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("dryRun").GetBoolean(),
                $"bytes={doc.RootElement.GetProperty("bytes").GetInt32()}");
        });

        await Check("files_write writes and hashes the payload", async () =>
        {
            var text = await CallText(client, "files_write",
                new Dictionary<string, object?>
                { ["path"] = testFile, ["content"] = payload });
            using var doc = JsonDocument.Parse(text);
            var sha = doc.RootElement.GetProperty("sha256").GetString();
            return (doc.RootElement.GetProperty("written").GetBoolean() &&
                    sha == payloadHash,
                $"sha256={(sha == payloadHash ? "match" : "MISMATCH")}");
        });

        await Check("files_write refuses a path outside the root", async () =>
        {
            var result = await client.CallToolAsync("files_write",
                new Dictionary<string, object?>
                { ["path"] = "/home/verbhost/app/escape.txt", ["content"] = "x" });
            var text = FirstText(result);
            return (result.IsError == true && text.Contains("outside"), text);
        });

        await Check("files_write refuses a .. escape", async () =>
        {
            var result = await client.CallToolAsync("files_write",
                new Dictionary<string, object?>
                {
                    ["path"] = "/home/verbhost/data/test-area/../escape.txt",
                    ["content"] = "x",
                });
            var text = FirstText(result);
            return (result.IsError == true && text.Contains("outside"), text);
        });

        await Check("files_write refuses a symlink escape", async () =>
        {
            // test-area/link points at /tmp (fixture, set up on the host).
            var result = await client.CallToolAsync("files_write",
                new Dictionary<string, object?>
                {
                    ["path"] = "/home/verbhost/data/test-area/link/escape.txt",
                    ["content"] = "x",
                });
            var text = FirstText(result);
            return (result.IsError == true && text.Contains("outside"), text);
        });

        // Stack verbs cycle the throwaway stack fixture
        // (/srv/stacks/verbhost-test-stack, one alpine sleeper).
        await Check("stacks_up dry-run parses the fixture stack", async () =>
        {
            var text = await CallText(client, "stacks_up",
                new Dictionary<string, object?>
                { ["stack"] = "verbhost-test-stack", ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            var services = doc.RootElement.GetProperty("services").GetArrayLength();
            return (doc.RootElement.GetProperty("dryRun").GetBoolean() && services >= 1,
                $"services={services}");
        });

        await Check("stacks_up brings the fixture up", async () =>
        {
            var text = await CallText(client, "stacks_up",
                new Dictionary<string, object?> { ["stack"] = "verbhost-test-stack" });
            using var doc = JsonDocument.Parse(text);
            var ok = doc.RootElement.GetProperty("done").GetBoolean();
            var list = await CallText(client, "docker_list");
            return (ok && list.Contains("verbhost-stack-test"),
                "container visible in docker_list");
        });

        await Check("stacks_down brings the fixture down", async () =>
        {
            var text = await CallText(client, "stacks_down",
                new Dictionary<string, object?> { ["stack"] = "verbhost-test-stack" });
            using var doc = JsonDocument.Parse(text);
            var ok = doc.RootElement.GetProperty("done").GetBoolean();
            var list = await CallText(client, "docker_list");
            return (ok && !list.Contains("verbhost-stack-test"),
                "container gone from docker_list");
        });

        // systemd.restart: the fixture unit is allow-listed; ssh.service
        // is not, and must be refused before anything is attempted.
        await Check("systemd_restart dry-run reads the fixture unit", async () =>
        {
            var text = await CallText(client, "systemd_restart",
                new Dictionary<string, object?>
                { ["unit"] = "verbhost-test.service", ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("loadState").GetString() == "loaded",
                $"active={doc.RootElement.GetProperty("activeState").GetString()}");
        });

        await Check("systemd_restart restarts the fixture unit", async () =>
        {
            var text = await CallText(client, "systemd_restart",
                new Dictionary<string, object?> { ["unit"] = "verbhost-test.service" });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("restarted").GetBoolean() &&
                    doc.RootElement.GetProperty("activeState").GetString() == "active",
                $"since={doc.RootElement.GetProperty("activeSince").GetString()}");
        });

        await Check("systemd_restart refuses a unit off the allow-list", async () =>
        {
            var result = await client.CallToolAsync("systemd_restart",
                new Dictionary<string, object?>
                { ["unit"] = "ssh.service", ["dryRun"] = true });
            var text = FirstText(result);
            return (result.IsError == true && text.Contains("allow-list"), text);
        });

        // The gated flow: validation is instant, the action waits for
        // Brauk. The files_delete check files a REAL approval in his
        // queue (deleting a throwaway test file) — it stays pending
        // until he decides, which is the flow working as designed.
        await Check("media_restart dry-run validates Jellyfin", async () =>
        {
            var text = await CallText(client, "media_restart",
                new Dictionary<string, object?>
                { ["container"] = "jellyfin", ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("gated").GetBoolean(),
                $"state={doc.RootElement.GetProperty("state").GetString()}");
        });

        await Check("media_restart refuses a non-media container", async () =>
        {
            var result = await client.CallToolAsync("media_restart",
                new Dictionary<string, object?>
                { ["container"] = "verbhost-test", ["dryRun"] = true });
            var text = FirstText(result);
            return (result.IsError == true && text.Contains("not a media container"), text);
        });

        await Check("stacks_recreate dry-run validates the fixture stack", async () =>
        {
            var text = await CallText(client, "stacks_recreate",
                new Dictionary<string, object?>
                { ["stack"] = "verbhost-test-stack", ["dryRun"] = true });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("gated").GetBoolean(), "parsed ok");
        });

        string? approvalId = null;
        await Check("files_delete files a pending approval", async () =>
        {
            const string target = "/home/verbhost/data/test-area/delete-me.txt";
            await CallText(client, "files_write",
                new Dictionary<string, object?>
                { ["path"] = target, ["content"] = "delete me\n" });
            var text = await CallText(client, "files_delete",
                new Dictionary<string, object?> { ["path"] = target });
            using var doc = JsonDocument.Parse(text);
            approvalId = doc.RootElement.GetProperty("approvalId").GetString();
            return (doc.RootElement.GetProperty("status").GetString() == "pending" &&
                    approvalId is { Length: > 0 },
                $"approvalId={approvalId}");
        });

        await Check("approvals_status reports the request pending", async () =>
        {
            var text = await CallText(client, "approvals_status",
                new Dictionary<string, object?> { ["approvalId"] = approvalId });
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.GetProperty("status").GetString() == "pending",
                $"verb={doc.RootElement.GetProperty("verb").GetString()}");
        });

        await Check("approvals_status refuses an unknown id", async () =>
        {
            var result = await client.CallToolAsync("approvals_status",
                new Dictionary<string, object?> { ["approvalId"] = "doesnotexist" });
            var text = FirstText(result);
            return (result.IsError == true && text.Contains("No approval"), text);
        });

        if (limitedToken is not null)
        {
            McpClient? limited = null;
            await Check("limited identity: connect", async () =>
            {
                limited = await Connect(endpoint, limitedToken);
                return (true, "session established");
            });

            if (limited is not null)
            {
                await using var limitedSession = limited;

                await Check("limited identity: verbhost_info allowed", async () =>
                {
                    var text = await CallText(limited, "verbhost_info");
                    return (text.Contains("\"agent\""), "called ok");
                });

                await Check("limited identity: host_status denied by scope", async () =>
                {
                    var result = await limited.CallToolAsync(
                        "host_status", new Dictionary<string, object?>());
                    var text = FirstText(result);
                    return (result.IsError == true && text.Contains("lacks scope"), text);
                });

                await Check("limited identity: docker_restart denied by scope", async () =>
                {
                    var result = await limited.CallToolAsync(
                        "docker_restart",
                        new Dictionary<string, object?>
                        { ["container"] = "verbhost-test", ["dryRun"] = true });
                    var text = FirstText(result);
                    return (result.IsError == true && text.Contains("lacks scope"), text);
                });

                await Check("limited identity: files_write denied by scope", async () =>
                {
                    var result = await limited.CallToolAsync(
                        "files_write",
                        new Dictionary<string, object?>
                        {
                            ["path"] = "/home/verbhost/data/test-area/x.txt",
                            ["content"] = "x",
                            ["dryRun"] = true,
                        });
                    var text = FirstText(result);
                    return (result.IsError == true && text.Contains("lacks scope"), text);
                });

                await Check("limited identity: media_restart denied by scope", async () =>
                {
                    var result = await limited.CallToolAsync(
                        "media_restart",
                        new Dictionary<string, object?>
                        { ["container"] = "jellyfin", ["dryRun"] = true });
                    var text = FirstText(result);
                    return (result.IsError == true && text.Contains("lacks scope"), text);
                });

                await Check("limited identity: approvals_status denied by scope", async () =>
                {
                    var result = await limited.CallToolAsync(
                        "approvals_status",
                        new Dictionary<string, object?>
                        { ["approvalId"] = "whatever" });
                    var text = FirstText(result);
                    return (result.IsError == true && text.Contains("lacks scope"), text);
                });
            }
        }

        Console.WriteLine(_failures == 0
            ? "ALL CHECKS PASSED"
            : $"{_failures} CHECK(S) FAILED");
        return _failures;
    }

    private static async Task<McpClient> Connect(Uri endpoint, string? token)
    {
        var headers = new Dictionary<string, string>();
        if (token is not null)
            headers["Authorization"] = $"Bearer {token}";

        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            AdditionalHeaders = headers,
        });
        return await McpClient.CreateAsync(transport);
    }

    private static async Task<string> CallText(McpClient client, string tool) =>
        await CallText(client, tool, new Dictionary<string, object?>());

    private static async Task<string> CallText(
        McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(tool, args);
        if (result.IsError == true)
            throw new InvalidOperationException(
                $"{tool} returned an error: {FirstText(result)}");
        return FirstText(result);
    }

    private static string FirstText(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? "";

    private static async Task Check(
        string name, Func<Task<(bool ok, string detail)>> body)
    {
        try
        {
            var (ok, detail) = await body();
            Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name} - {detail}");
            if (!ok)
                _failures++;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FAIL] {name} - {ex.GetType().Name}: {ex.Message}");
            _failures++;
        }
    }
}
