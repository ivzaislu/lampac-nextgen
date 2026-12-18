---
name: lampac-mcp
description: >-
  Operate a running Lampac NextGen server through the lampac-mcp admin
  bridge: connect over stdio or SSH tunnel, inspect status, modules, and
  plugins, edit module files, scaffold and activate modules with
  automatic rollback, read logs, and safe-restart. Use for any live-server
  task instead of editing the source tree or pushing files over SSH.
---

# Lampac MCP bridge

Operate a **running** Lampac instance. The bridge is `tools/lampac-mcp/`: a
standalone .NET 10 MCP server that talks to the AdminPanel API and the
`module/` tree of one server. It does not change core behavior and does not
expose other instances. Install and environment reference:
[tools/lampac-mcp/README.md](../../../tools/lampac-mcp/README.md). Also read
[lampac-repo](../lampac-repo/SKILL.md); the role card is
[`.agents/agents/lampac-mcp.md`](../../agents/lampac-mcp.md).

## Invariants

- The endpoint is loopback-only and has no built-in OAuth. Never expose or
  proxy `/mcp` without an external TLS + OAuth 2.1 gateway.
- The AdminPanel root password lives in `LAMPAC_PASSWORD_FILE` on the
  server. It is never returned to a client and never enters a diff, prompt,
  or doc.
- Writes, logs, and restart are opt-in: `LAMPAC_MCP_ALLOW_WRITE`,
  `LAMPAC_MCP_ALLOW_LOGS`, `LAMPAC_MCP_ALLOW_RESTART`. Ask for only the
  flags the task needs.
- With the bridge reachable, do module edits through it, not SSH file
  pushes: it enforces path bounds and keeps `.bak-mcp` backups.

## Connect

On the server the bridge runs next to Lampac (for example as systemd).
Two client shapes:

1. **Local client** — stdio: the client spawns
   `dotnet .../lampac-mcp.dll`, or streamable-HTTP at
   `http://127.0.0.1:8765/mcp`.
2. **Remote agent** — tunnel first, then the same loopback URL:

   ```bash
   ssh -N -L 8765:127.0.0.1:8765 <user>@<lampac-host>
   ```

   ```json
   { "mcpServers": { "lampac": { "url": "http://127.0.0.1:8765/mcp" } } }
   ```

After a bridge upgrade, reconnect: a client session opened before the
upgrade keeps its stale tool catalog and reports `Unknown tool` for the new
names.

## Tools

| Group | Tools | Gate |
| ----- | ----- | ---- |
| Read-only | `lampac_status`, `lampac_plugins`, `lampac_modules`, `lampac_module_read`, `lampac_module_validate`, `lampac_profiles_count` | none |
| Write | `lampac_plugin_add`, `lampac_plugin_set_enabled`, `lampac_plugin_delete`, `lampac_module_write`, `lampac_module_create`, `lampac_module_enable` | `ALLOW_WRITE` |
| Restart | `lampac_restart_safe`, `lampac_module_activate` | `ALLOW_RESTART`; activate also needs `ALLOW_WRITE` |
| Logs | `lampac_logs` | `ALLOW_LOGS` |

## Flows

Inspect: `lampac_status` → `lampac_modules` → `lampac_module_read`.

Edit an existing module: `lampac_module_read` → `lampac_module_write` →
`lampac_module_activate`. A `.cs` write reports `restart_required_for_cs`;
already-loaded dynamic modules hot-reload after a short debounce, a new
module needs the restart.

New module:

1. `lampac_module_create` with `template: "online"` (VOD provider:
   `BaseOnlineController` + `IModuleOnline`) or `"service"` (utility:
   `IModuleLoaded` + custom routes). The module stays `enable:false`.
2. `lampac_module_write` the provider or service logic.
3. `lampac_module_validate` — manifest JSON, tree completeness, and C#
   files missing from `tree` (they would never compile). It does not
   compile code.
4. `lampac_module_activate` — validate, enable, safe restart, health poll
   (`waitSeconds`, default 30). If Lampac never comes back healthy, the
   module is disabled again and restarted: automatic rollback.

Activate caveats seen on live servers:

- A broken **enabled** module crashes the whole Lampac startup; the
  rollback exists for exactly that. Never flip `enable` without activate.
- Verify-and-rollback finishes **on the server** even when the client
  times out or disconnects. On a timeout, confirm the outcome with
  `lampac_status` and the manifest's `enable` flag before retrying.
- While viewers stream, the safe-restart script refuses (exit 2): the
  module stays enabled but unloaded until the next restart. Do not force.

Plugins: add, enable, and delete touch only the existing
`LampaWeb.customPlugins` section of `init.conf`; a full add+delete cycle
leaves the section byte-identical.

## Module facts

- Modules live under `<LAMPAC_ROOT>/module/<name>`; a manifest-less
  directory is a container whose subdirectories are modules.
- `manifest.json`: `enable` decides compilation, `dynamic:true` means
  CSharpEval compiles it at startup, `tree` lists the compiled files.
- These rules mirror `Core/Startup.cs`. When loader discovery changes,
  `ModuleStore.cs` in the bridge must follow.

## Out of scope

- `Core/`, `Shared/`, and `Modules/` source edits — area agents own those.
- Server configuration beyond the bridge's own env and restart script.
- Helper scripts inside this skill folder — the bridge is the tooling.