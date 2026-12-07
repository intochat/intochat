using System.Globalization;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Bounded section renderer for Connections (OAuth, GitHub, Muncly, MCP),
/// Files mounts, and API Keys vault.
/// </summary>
internal static class SettingsConnectionsAndKeysView
{
    // On by default (the owner's decision): a public tunnel (cloudflared) to this machine's hooks listener, never its edge, so
    // GitHub and Linear can deliver live updates. Switched off, connections still catch up after each start.
    private static Node WebhooksTunnelSwitch(SettingsChildren children, ConnectionsSettingsState state, bool isOn)
    {
        const string label = "Live GitHub and Linear updates through a public tunnel";
        var managed = state.WebhooksTunnelManaged || state.IsManaged(SettingsControls.WebhooksTunnel);
        var shown = managed ? $"{label} (managed)" : state.WebhooksTunnelOwner ? label : $"{label} (this PC's owner only)";
        return VStack(Space.Xs)[
            children.ToggleSwitch(SettingsControls.WebhooksTunnel,
                new ToggleSwitchProps(shown, IsEnabled: !managed && state.WebhooksTunnelOwner, AutomationName: label, IsOn: isOn)),
            MutedText("Opens a cloudflared tunnel to this PC's webhook listener only. Off: connections catch up after each start.")
        ];
    }

    public static Node RenderConnectionsSection(ConnectionsSettingsState state, string? subPage, SettingsChildren children)
    {
        var active = (state.ActiveConnections ?? [])
            .OrderBy(static c => c.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (!string.IsNullOrWhiteSpace(subPage))
        {
            var matched = active.FirstOrDefault(c =>
                string.Equals(c.ConnectorId, subPage, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.ConnectionId, subPage, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Key, subPage, StringComparison.OrdinalIgnoreCase));
            var statusText = matched?.Status.ToString() ?? "Not connected";
            return SettingsViewRenderer.DetailSubPage(
                $"Connections / {subPage}",
                $"ConnectionPage · {subPage}",
                "Live connection status, endpoint, and capability bindings.",
                [
                    ["Connector", matched?.ConnectorId ?? subPage],
                    ["Neuron URI", $"neuron://local/{matched?.Key ?? $"connection/{subPage}"}"],
                    ["Status", statusText],
                    ["Account", matched?.Account ?? "Not configured"],
                ],
                "conn:back",
                "Back to Connections");
        }

        var offers = state.AvailableConnectors is { Length: > 0 }
            ? state.AvailableConnectors
            :
            [
                new SettingsConnectorOffer("github", "GitHub", ["device", "oauth", "pat"], "GitHub"),
                new SettingsConnectorOffer("muncly", "Muncly CRM", ["bearer-token"], "Muncly CRM"),
                new SettingsConnectorOffer("google-drive", "Google Drive", ["oauth"], "Google Drive"),
                new SettingsConnectorOffer("gmail", "Gmail", ["oauth"], "Gmail"),
                new SettingsConnectorOffer("salesforce", "Salesforce", ["oauth"], "Salesforce"),
                new SettingsConnectorOffer("mcp", "MCP Servers", ["bearer-token"], "MCP"),
            ];

        var activeRows = active.Select(static conn =>
        {
            var statusKind = conn.Status switch
            {
                ConnectionStatus.Connected => StatusKind.Done,
                ConnectionStatus.Expired => StatusKind.NeedsYou,
                ConnectionStatus.Failing => StatusKind.Error,
                _ => StatusKind.Idle,
            };
            var statusLabel = conn.Status switch
            {
                ConnectionStatus.Connected when conn.ToolCount > 0 => $"Connected · {conn.ToolCount} tools",
                ConnectionStatus.Connected => "Connected",
                ConnectionStatus.Expired => "Expired",
                ConnectionStatus.Failing => string.IsNullOrWhiteSpace(conn.Detail) ? "Failing" : $"Failing · {conn.Detail}",
                _ => "Disconnected",
            };
            var subtitle = !string.IsNullOrWhiteSpace(conn.Account)
                ? conn.Account!
                : !string.IsNullOrWhiteSpace(conn.Endpoint) ? conn.Endpoint! : conn.Key;

            return (Node)SettingRow(
                $"conn:active:{conn.ConnectorId}:{conn.ConnectionId}",
                conn.DisplayName,
                subtitle,
                control: HStack(Space.Sm)[
                    StatusPill(statusKind, statusLabel),
                    Button("Probe", Icons.RefreshCw)
                        .Key($"conn:probe:{conn.ConnectorId}:{conn.ConnectionId}")
                        .Small()
                        .Sends(new SettingsProbeConnection(conn.ConnectorId, conn.ConnectionId)),
                    DangerButton("Disconnect", Icons.Trash2)
                        .Key($"conn:disconnect:{conn.ConnectorId}:{conn.ConnectionId}")
                        .Small()
                        .Sends(new SettingsDisconnectConnection(conn.ConnectorId, conn.ConnectionId))
                ]);
        }).ToArray();

        var oauthOffers = offers
            .Where(static o => !string.Equals(o.Id, "github", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(o.Id, "muncly", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(o.Id, "mcp", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var oauthRows = oauthOffers.Select(offer =>
        {
            var existing = active.FirstOrDefault(c => string.Equals(c.ConnectorId, offer.Id, StringComparison.OrdinalIgnoreCase));
            var isConnected = existing?.Status == ConnectionStatus.Connected;
            return (Node)SettingRow(
                $"conn:offer:{offer.Id}",
                offer.DisplayName,
                string.Join(", ", offer.AuthMethods),
                control: HStack(Space.Sm)[
                    StatusPill(isConnected ? StatusKind.Done : StatusKind.Idle, isConnected ? "Connected" : "Not connected"),
                    PrimaryButton(isConnected ? "Reconnect" : "Connect OAuth", "plug")
                        .Key($"conn:oauth:{offer.Id}")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, $"/connections/login/{offer.Id}")
                ]);
        }).ToArray();

        var connectedCount = active.Count(static c => c.Status == ConnectionStatus.Connected);

        var githubRows = new List<Node>
        {
            SettingRow("conn:github:device-flow", "GitHub Device Flow", "Sign in with GitHub; the brain registers its own webhook.",
                control: PrimaryButton("Sign in with GitHub (Device Flow)", "log-in")
                    .Key("settings:github:device-flow-start")
                    .Small()
                    .Sends(new SettingsStartDeviceFlow("github", "main")),
                below: !string.IsNullOrWhiteSpace(state.DeviceFlowUserCode)
                    ? VStack(Space.Xs)[
                        HStack(Space.Sm)[
                            StatusPill(StatusKind.NeedsYou, $"Code: {state.DeviceFlowUserCode}"),
                            Button("Open github.com/login/device ↗", "external-link")
                                .Key("settings:github:device-flow-open")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, state.DeviceFlowVerificationUri ?? "https://github.com/login/device"),
                            PrimaryButton("Complete Sign-In", Icons.Check)
                                .Key("settings:github:device-flow-complete")
                                .Small()
                                .Sends(new SettingsCompleteDeviceFlow(state.DeviceFlowId ?? ""))
                        ],
                        !string.IsNullOrWhiteSpace(state.DeviceFlowStatus) ? MutedText(state.DeviceFlowStatus!).ToNode() : null
                    ].ToNode()
                    : !string.IsNullOrWhiteSpace(state.DeviceFlowStatus) ? MutedText(state.DeviceFlowStatus!).ToNode() : null),
        };
        if (state.WebhooksTunnelOn is { } tunnelOn)
        {
            githubRows.Add(SettingRow("conn:github:tunnel", "Webhook tunnel",
                below: WebhooksTunnelSwitch(children, state, tunnelOn)));
        }
        githubRows.Add(SettingRow("conn:github:pat", "Fine-Grained PAT",
            below: SettingsControls.GitHubPatForm(children, state)));

        var sections = new List<Node>
        {
            SettingsSection("active", "Active Connections",
                activeRows.Length > 0 ? activeRows : [SettingRow("conn:none", "No external connections yet", "Connect a service below.")],
                trailing: StatusPill(connectedCount > 0 ? StatusKind.Done : StatusKind.Idle, $"{connectedCount} active connection(s)"),
                description: "Live connections projected from IConnectionCatalog and connected MCP tool servers"),
            SettingsSection("github", "GitHub", [.. githubRows],
                description: "Sign in with GitHub (Device Flow) or connect a repository via Fine-Grained PAT; the brain registers its own webhook"),
            SettingsSection("muncly", "Muncly CRM",
            [
                SettingRow("conn:muncly-form", "Muncly CRM workspace", "Connect your Muncly CRM workspace and MCP tools on connection/mcp/muncly-crm",
                    below: SettingsControls.MunclyConnectForm(children, state)),
            ]),
        };

        if (oauthRows.Length > 0)
        {
            sections.Add(SettingsSection("oauth", "Cloud Services (OAuth)", oauthRows,
                description: "Authorize Google Drive, Gmail, Salesforce, and other catalog connectors"));
        }

        sections.Add(RenderMcpServersSection(state));
        sections.Add(SettingsSection("mcp-add", "Add Authenticated MCP Server",
        [
            SettingRow("conn:mcp-add-form", "Streamable HTTP MCP server", "Connect any Streamable HTTP MCP server with an optional Bearer token sealed in your vault",
                below: SettingsControls.McpAddFormControl(children, state)),
        ]));

        return SettingsPage(
            "connections",
            "Connections",
            [.. sections],
            line: "Catalog-driven external accounts, GitHub, Muncly CRM, and authenticated MCP servers.",
            meta: StatusPill(StatusKind.Done, $"{offers.Length} connector(s) available"),
            trailing: Button("Refresh", Icons.RefreshCw)
                .Key("conn:refresh")
                .Small()
                .Sends(new SettingsRefreshConnections()));
    }

    // Every MCP server this brain knows, connected or not, with its tools and last error and a way to remove it.
    private static Node RenderMcpServersSection(ConnectionsSettingsState state)
    {
        var servers = (state.McpServers ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s.Name))
            .GroupBy(static s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g.First())
            .OrderBy(static s => s.Name, StringComparer.Ordinal)
            .ToArray();

        var rows = servers
            .Select(static s => (IReadOnlyList<string>)
            [
                string.IsNullOrWhiteSpace(s.Title) ? s.Name : s.Title,
                s.Url,
                s.Connected ? "Connected" : "Disconnected",
                s.ToolCount.ToString(CultureInfo.InvariantCulture),
                s.Error ?? "",
            ])
            .ToArray();

        var sectionRows = new List<Node>();
        if (servers.Length > 0)
        {
            sectionRows.Add(Table("MCP servers", ["Title", "URL", "Status", "Tools", "Error"], rows));
            foreach (var server in servers)
            {
                sectionRows.Add(SettingRow(
                    $"mcp:row:{server.Name}",
                    string.IsNullOrWhiteSpace(server.Title) ? server.Name : server.Title,
                    server.Url,
                    control: HStack(Space.Sm)[
                        StatusPill(
                            server.Connected ? StatusKind.Done : !string.IsNullOrWhiteSpace(server.Error) ? StatusKind.Error : StatusKind.Idle,
                            server.Connected ? $"Connected · {server.ToolCount} tool(s)" : !string.IsNullOrWhiteSpace(server.Error) ? server.Error! : "Disconnected"),
                        DangerButton("Remove", Icons.Trash2)
                            .Key($"mcp:{server.Name}")
                            .Small()
                            .Sends(new SettingsMcpRemove(server.Name))
                    ]));
            }
        }
        else
        {
            sectionRows.Add(SettingRow("mcp:none", "No MCP servers configured yet."));
        }

        return SettingsSection("mcp-servers", "MCP tool servers", [.. sectionRows],
            description: "Streamable HTTP MCP servers whose tools reach Ino");
    }

    public static Node RenderFilesSection(ConnectionsSettingsState state)
    {
        var active = state.ActiveConnections ?? [];
        IReadOnlyList<string>[] mountRows =
        [
            ["IntoChat Storage", "neuron://local/local-cloud/main", "Connected"],
            ["Local Computer Root", "neuron://local/disk.files", "Connected"],
            .. active.Select(static (c, idx) => (IReadOnlyList<string>)[$"Connected Mount {idx + 1}", c.Key, c.Status.ToString()]),
        ];

        return SettingsPage(
            "files",
            "Files",
            [
                SettingsSection("mounts", "Mounted file roots",
                [
                    Table("Mounted file roots", ["Mount", "Address", "Status"], mountRows),
                    SettingRow("files:conflicts", "File conflicts", "Inspect and resolve conflicted file revisions.",
                        control: Button("Resolve file conflict sheet", "git-compare")
                            .Key("files:conflict-sheet")
                            .Small()
                            .Sends(new SettingsNavigate("files", "", "conflict"))),
                ], trailing: StatusPill(StatusKind.Done, $"{mountRows.Length} mounted root(s)")),
            ],
            line: "Manage IntoChat cloud storage, connected mounts, and local disk roots.");
    }

    public static Node RenderKeysSection(ModelsBillingSettingsState state, SettingsChildren children)
    {
        var keyRows = ProviderCredentialCatalog.All.Select(provider =>
        {
            var source = ProviderCredentialCatalog.ResolveSource(state, provider);
            var (statusKind, statusLabel) = source switch
            {
                CredentialSource.Vault => (StatusKind.Done, "Saved in vault"),
                CredentialSource.WorkspaceManaged => (StatusKind.Done, "Workspace managed"),
                _ => (StatusKind.Idle, "Not set"),
            };

            return (Node)SettingRow(
                $"keys:{provider.SecretName}",
                provider.DisplayName,
                provider.ModelsSummary,
                control: StatusPill(statusKind, statusLabel),
                below: SettingsControls.ProviderKeyInlineForm(
                    children,
                    state,
                    provider,
                    hasVaultKey: source == CredentialSource.Vault));
        }).ToArray();

        var vaultItems = state.ExternalVaultItems ?? [];
        var vaultRows = new List<Node>
        {
            SettingRow(
                "keys:seal-custom-secret",
                "Personal encrypted vault",
                "Seal any custom secret or token directly into your brain vault; apps only ever receive its secret:// reference.",
                control: Button("Seal custom secret", Icons.KeyRound)
                    .Key("keys:open-secret-vault")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, "os://window/secure")),
            SettingRow(
                "keys:external-vault",
                "External credential vault",
                state.ExternalVaultConnected
                    ? $"{vaultItems.Count} item(s) available via op:// or bw:// references."
                    : "Optional 1Password Connect or Vaultwarden bridge (configure IntoChatOS:Secrets:OnePassword or Vaultwarden).",
                control: StatusPill(
                    state.ExternalVaultConnected ? StatusKind.Done : StatusKind.Idle,
                    state.ExternalVaultConnected ? "Connected" : "Optional")),
        };
        if (vaultItems.Count > 0)
        {
            IReadOnlyList<string>[] itemTable = [.. vaultItems.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            vaultRows.Add(Table("External vault items", ["Item", "Vault", "Category"], itemTable));
        }

        return SettingsPage(
            "keys",
            "Vault & API keys",
            [
                SettingsSection("vault-keys", "Provider keys", keyRows),
                SettingsSection("credential-vault", "Secret vault", [.. vaultRows]),
            ],
            line: "Use your own provider keys in your encrypted vault, seal custom secrets, or link 1Password Connect / Vaultwarden.");
    }
}
