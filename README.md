# Verbhost

**Governed host access for AI agents.** Verbhost is a daemon for a Linux host
that gives every agent harness on the box a scoped, audited way to act on the
machine — a fixed menu of named verbs over MCP, instead of a shell.

- **Verbs, never a shell.** The tool surface is the security model: agents
  call `host.status`, `docker.list`, and (later) gated actions like
  `docker.restart` — there is no run-anything endpoint.
- **One identity per harness.** Each harness (Agent Zero, Hermes, OpenClaw,
  MausBot, …) gets its own token and scope set, however many bots live
  inside it. The server stores only SHA-256 token hashes.
- **Everything is audited.** Every call — allowed, denied, or failed — is
  appended to a JSONL audit log.
- **Approvals don't time out.** Gated verbs return a pending handle agents
  can poll, so a human approval can take as long as it takes.
- **Two ports, on purpose.** The MCP endpoint and the webUI live on separate
  ports (defaults 8730 / 8731) so they can be firewalled and exposed
  independently. LAN/Tailscale only — never a public door.

## Status

Phase 1 (in progress): daemon skeleton — token auth, audit log, read-only
verbs (`verbhost.info`, `host.status`, `host.disks`, `docker.list`).
The webUI (connections, privilege matrix, approval queue) is Phase 2;
gated action verbs are Phase 3.

## Build & run

```sh
dotnet build
dotnet run --project src/Verbhost.Daemon
```

Configuration: agent identities live in `verbhost.json` beside the binary
(see `verbhost.example.json`). Hash a token with:

```sh
verbhost --hash-token <token>
```

Verify a running deployment the way an agent would see it — the built-in
client test connects with the official SDK and exercises the happy paths
plus the refusals (no token, bad token, missing scope):

```sh
verbhost --client-test http://127.0.0.1:8730/mcp <tokenFile> [limitedTokenFile]
```

Deployment is a self-contained single-file publish — the host needs no
.NET runtime:

```sh
dotnet publish src/Verbhost.Daemon -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
```

## Design

The full design map — constitution, verb catalog, privilege model, and the
phased roadmap — lives in the project notes; the load-bearing rules:

1. A fixed verb menu, never a generic shell tool.
2. Least privilege per harness identity; default-deny scopes.
3. Rollout order: read → act → gated.
4. Everything audited, including denials.
5. Policy lives in code, not in agent prompts.
6. LAN/Tailscale only.

## License

To be decided before any public release.
