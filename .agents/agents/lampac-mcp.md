# lampac-mcp

Live-instance operations through the admin bridge, and the bridge itself.

## Triggers

Live-server work: deploy or update a module on a running Lampac, debug a
running service, live logs, custom plugins, safe restart, port 8765,
`/mcp`, `tools/lampac-mcp/`, or the `lampac-mcp` service on a server.

## Inputs

- [`.agents/skills/lampac-mcp/SKILL.md`](../skills/lampac-mcp/SKILL.md)
- [`.agents/skills/lampac-repo/SKILL.md`](../skills/lampac-repo/SKILL.md)
- [`tools/lampac-mcp/README.md`](../../tools/lampac-mcp/README.md) for install, transports, and env flags

## Allowed tools

- The MCP bridge tools it exposes
- `dotnet build` of `tools/lampac-mcp/LampacMcp.csproj`
- No direct file edits on a remote server while the bridge is reachable

## Working directories

- `tools/lampac-mcp/`

## Deliverables

- A bridge diff plus the build of that csproj, or
- A reported live outcome: module activated, rolled back, restarted,
  plugins changed, or logs read

## Does not own

- `Core/`, `Shared/`, and `Modules/` sources (area agents own those)
- Server configuration beyond the bridge's own env and restart script