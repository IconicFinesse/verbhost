using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;

namespace Verbhost.Daemon.Tools;

/// <summary>File verbs, fenced to the calling identity's allowed roots.
/// The fence is the whole design: paths are canonicalized with every
/// symlink in the chain resolved BEFORE the root check, so "..", link
/// farms, and friends can't walk out of the fence. The parent directory
/// must already exist (no implicit mkdir), the target must not be a
/// symlink, and content is capped at 1 MiB.</summary>
[McpServerToolType]
public sealed class FilesTools(IHttpContextAccessor http, AuditLog audit)
    : ToolBase(http, audit)
{
    private const int MaxContentBytes = 1_048_576;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [McpServerTool(Name = "files_write")]
    [Description("Write a text file (UTF-8, max 1 MiB) at an absolute path " +
                 "inside your identity's allowed roots. Creates or overwrites. " +
                 "The parent directory must exist. With dryRun=true, validates " +
                 "the fence and reports only.")]
    public Task<string> FilesWrite(
        [Description("Absolute path of the file to write.")] string path,
        [Description("The full file content (text, UTF-8).")] string content,
        [Description("Validate and report only; change nothing.")] bool dryRun = false) => Run(
        "files.write", "act", "files.write",
        () =>
        {
            content ??= "";
            var bytes = Encoding.UTF8.GetByteCount(content);
            if (bytes > MaxContentBytes)
            {
                throw new McpException(
                    $"Content is {bytes} bytes; the limit is {MaxContentBytes}.");
            }

            var resolved = ResolveInsideRoots(Agent.AllowedRoots, Agent.Id, path);

            if (Directory.Exists(resolved))
                throw new McpException($"'{path}' is a directory.");

            var parent = Path.GetDirectoryName(resolved);
            if (parent is null || !Directory.Exists(parent))
                throw new McpException($"The parent directory of '{path}' does not exist.");

            var existed = File.Exists(resolved);
            var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

            if (dryRun)
            {
                return Task.FromResult(JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    action = "write",
                    path = resolved,
                    bytes,
                    sha256 = hash,
                    wouldCreate = !existed,
                    wouldOverwrite = existed,
                }, Indented));
            }

            File.WriteAllText(resolved, content, new UTF8Encoding(false));
            return Task.FromResult(JsonSerializer.Serialize(new
            {
                written = true,
                path = resolved,
                bytes,
                sha256 = hash,
                created = !existed,
                overwritten = existed,
            }, Indented));
        },
        result => $"path={JsonField(result, "path")}");

    /// <summary>Canonicalize the requested path (resolving every symlink
    /// in its existing chain) and prove it sits inside one of the caller's
    /// allowed roots. Any doubt is a refusal. Static so the gated
    /// executor re-validates with the same fence at execution time.</summary>
    internal static string ResolveInsideRoots(
        IReadOnlyList<string> roots, string agentId, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new McpException("The path must be absolute.");

        if (roots.Count == 0)
        {
            throw new McpException(
                $"Identity '{agentId}' has no allowed roots; file verbs are closed to it.");
        }

        // Never write through a symlink at the target itself.
        if (new FileInfo(path).LinkTarget is not null)
            throw new McpException($"Refusing to write through a symlink: '{path}'.");

        var resolved = ResolvePath(path);
        foreach (var root in roots)
        {
            var resolvedRoot = ResolvePath(root);
            if (IsWithin(resolved, resolvedRoot))
                return resolved;
        }

        throw new McpException($"'{path}' is outside this identity's allowed roots.");
    }

    private static bool IsWithin(string candidate, string root)
    {
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootWithSep, StringComparison.Ordinal);
    }

    /// <summary>Absolute, dot-free, symlink-resolved form of a path:
    /// resolve the deepest existing ancestor's whole link chain, then
    /// re-append the not-yet-existing tail.</summary>
    private static string ResolvePath(string path)
    {
        var full = Path.GetFullPath(path);

        var current = full;
        var tail = new List<string>();
        while (!File.Exists(current) && !Directory.Exists(current))
        {
            var parent = Path.GetDirectoryName(current);
            if (parent is null)
                break;
            tail.Insert(0, Path.GetFileName(current));
            current = parent;
        }

        var resolved = ResolveLinks(current);
        foreach (var segment in tail)
            resolved = Path.Combine(resolved, segment);
        return Path.GetFullPath(resolved);
    }

    private static string ResolveLinks(string existingPath)
    {
        var root = Path.GetPathRoot(existingPath) ?? "/";
        var parts = existingPath[root.Length..]
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        var current = root;
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current)
                ? new DirectoryInfo(current)
                : new FileInfo(current);
            if (info.LinkTarget is not null)
            {
                var final = info.ResolveLinkTarget(returnFinalTarget: true);
                if (final is not null)
                    current = final.FullName;
            }
        }
        return current;
    }
}
