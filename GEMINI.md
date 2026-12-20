---
description: Workspace rules for IntoChat (codegraph MCP and build/run guidance).
---

# IntoChat Workspace Rules

- **Use Codegraph MCP first**: Call `codegraph_explore` (via `call_mcp_tool` on server `codegraph`) with `projectPath: "E:\\intochat\\intochat"` for architecture questions, symbol lookups, and impact analysis before making edits.
- **Automatic index refresh**: Building `IntoChat.OS.AppHost` (including via `aspire start`) automatically runs the `RefreshCodeGraph` MSBuild target in `Directory.Build.targets` to sync `E:\intochat\intochat\.codegraph\codegraph.db`. If a symbol or file path from `codegraph_explore` doesn't exist on disk after a brand-new edit, check the workspace directly.
- **ALWAYS verify runtime changes via Aspire telemetry**: Never claim a runtime/UI/backend change works based only on `dotnet build` or `dart analyze`. Always verify live execution end-to-end against the running Aspire AppHost using Aspire telemetry (`aspire resources`, `aspire logs`, Aspire Dashboard / OTLP traces, and live HTTP/MCP calls) before reporting completion.
