# Settings
Role: Shell
Shipped: true
Operations: open, read, refresh-connections, save-preferences, reload-preferences, reconcile-preferences, navigate, go-back, export-brain, import-brain, set-variable, set-budget, connection-probe, connection-disconnect, device-flow-start, device-flow-complete, mcp-add, mcp-remove, app-setting, mint-friend-code, redeem-friend-code, unfriend, lookup-handle, set-friend-permission

Declarative System Settings shell for IntoChat OS.
Owns navigation (`SettingsAppState`) and delegates section hydration/signal routing to `SettingsSignalRouter`
and page rendering to `SettingsHost`.
