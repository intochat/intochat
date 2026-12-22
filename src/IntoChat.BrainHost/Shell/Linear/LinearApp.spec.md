# Linear
Role: Operator
Shipped: true
Operations: open, sync, sign-in

Built-in Linear app (`app.linear`) over the brain's Linear workspace connection (`{brain}/connection/linear/{id}`) and 1:1
Linear aggregate twins (`linear.team`, `linear.project`, `linear.issue`). Not connected, it offers Sign in with Linear (OAuth,
PKCE, as the IntoChat app) and a personal API key through a server-side FormControl; connected, it lists the workspace's
issues from the team aggregate twin. Its connection, MCP tools, Ino access and notifications live in Settings > Apps > Linear
(`LinearSettings`).
