using DigitalBrain.Capabilities.Connections;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Providers, cluster inference nodes, web search keys, and API keys subpages for <see cref="AiSection"/>.</summary>
internal static class AiProvidersSubpage
{
    public static IReadOnlyList<SettingsGroupModel> ProvidersGroups(ModelsBillingSettingsState state) =>
        AiLocalRuntimeSubpage.InstallsAllowed(state)
            ? [InferenceNodesGroup(state), ProvidersGroup(state), AiLocalRuntimeSubpage.InstallsGroup(state)]
            : [InferenceNodesGroup(state), ProvidersGroup(state)];

    public static SettingsGroupModel InferenceNodesGroup(ModelsBillingSettingsState state)
    {
        var nodes = state.InferenceNodes ?? [];
        var rows = new List<SettingsRowModel>(nodes.Length + 1);
        foreach (var node in nodes)
        {
            var (kind, badge) = node.Status switch
            {
                ConnectionStatus.Connected => (StatusKind.Done, $"Connected · {node.Models.Length} models"),
                ConnectionStatus.Expired => (StatusKind.NeedsYou, "Auth expired"),
                ConnectionStatus.Failing => (StatusKind.Error, string.IsNullOrWhiteSpace(node.Detail) ? "Unreachable" : $"Failing · {node.Detail}"),
                _ => (StatusKind.Idle, "Disconnected"),
            };
            rows.Add(new SettingsRowModel(
                $"models:node:{node.ConnectionId}",
                node.Title,
                $"{node.Endpoint} · {node.Capabilities}",
                Control: _ => OverflowSafeActionRow(
                [
                    StatusPill(kind, badge),
                    SoftButton("Probe", Icons.RefreshCw)
                        .Key($"models:node-probe:{node.ConnectionId}")
                        .Small()
                        .Sends(new SettingsProbeConnection(IInferenceConnection.ConnectorId, node.ConnectionId))
                        .ToNode(),
                    DangerButton("Disconnect", Icons.Trash2)
                        .Key($"models:node-disconnect:{node.ConnectionId}")
                        .Small()
                        .Sends(new SettingsDisconnectConnection(IInferenceConnection.ConnectorId, node.ConnectionId))
                        .ToNode(),
                ], maxVisible: 3, automationName: $"{node.Title} node actions")));
        }

        rows.Add(new SettingsRowModel(
            "models:node:add",
            "Connect NVIDIA DGX Spark or OpenAI-compatible server",
            "Attach vLLM, NVIDIA NIM / Riva, Ollama, or llama.cpp over LAN or Sovereign WireGuard with an optional vault-sealed Bearer key.",
            Below: ctx => SettingsControls.InferenceNodeAddFormControl(ctx.Children, state)));

        return new SettingsGroupModel(
            "inference-nodes",
            "Cluster & LAN inference nodes (DGX Spark · vLLM · NIM)",
            rows,
            Description: "Probe discovers /v1/models (including newly fine-tuned LoRA adapters) and makes them available across Chat, Think, Embed, Hear, and Speak.");
    }

    public static SettingsGroupModel ProvidersGroup(ModelsBillingSettingsState state)
    {
        var providers = state.Providers is { Length: > 0 } ? state.Providers : SettingsProviderProjection.DefaultProviders(state);
        var hardwareLine = !state.IsCloudTopology && state.Device is { Hardware: { } hw }
            ? SettingsProviderProjection.FormatHardwareLine(hw)
            : null;
        var rows = new List<SettingsRowModel>(providers.Length + 1);
        if (!string.IsNullOrWhiteSpace(hardwareLine))
        {
            rows.Add(new SettingsRowModel("models:hardware", "This PC", hardwareLine));
        }

        foreach (var provider in providers)
        {
            var isReady = provider.Status.StartsWith("Ready", StringComparison.Ordinal);
            var credDesc = ProviderCredentialCatalog.All.FirstOrDefault(c =>
                string.Equals(c.Id, provider.Provider.ToString(), StringComparison.OrdinalIgnoreCase));
            var source = credDesc is not null ? ProviderCredentialCatalog.ResolveSource(state, credDesc) : CredentialSource.Unset;

            rows.Add(new SettingsRowModel(
                $"models:provider:{provider.Label}",
                provider.Label,
                credDesc?.ModelsSummary,
                Control: _ => StatusPill(isReady ? StatusKind.Done : StatusKind.Idle, provider.Status),
                Below: credDesc is not null
                    ? ctx => SettingsControls.ProviderKeyInlineForm(ctx.Children, state, credDesc, hasVaultKey: source == CredentialSource.Vault)
                    : null,
                Icon: provider.Icon));
        }

        return new SettingsGroupModel("providers", "Cloud & on-device runtimes", rows,
            Description: "Paste a provider API key right inline to seal it into this brain's vault and unlock its models immediately.");
    }

    public static SettingsGroupModel WebSearchGroup(ModelsBillingSettingsState state)
    {
        var selectedProvider = SettingsControls.ResolveWebSearchProvider(state);
        var rows = new List<SettingsRowModel>
        {
            new("web:provider", "Web search provider", "External pages and MCP results are fenced as untrusted content.",
                Below: ctx => SettingsControls.InlineComboBox(ctx.Children, state.Variables, SettingsControls.WebSearchProvider, "Web search provider", selectedProvider,
                [
                    new ComboBoxOption(nameof(SearchProvider.Off), "Off"),
                    new ComboBoxOption(nameof(SearchProvider.Free), "Free (SearXNG / DuckDuckGo) — built-in, zero key"),
                    new ComboBoxOption(nameof(SearchProvider.Searxng), "SearXNG — free"),
                    new ComboBoxOption(nameof(SearchProvider.Brave), "Brave — ≈ $5 / 1k"),
                    new ComboBoxOption(nameof(SearchProvider.Tavily), "Tavily — 1k free / month"),
                    new ComboBoxOption(nameof(SearchProvider.Native), "Chat model's own search — billed by the provider"),
                ])),
        };
        if (string.Equals(selectedProvider, nameof(SearchProvider.Searxng), StringComparison.OrdinalIgnoreCase))
        {
            rows.Add(new SettingsRowModel("web:searxng-url", "SearXNG endpoint",
                Below: ctx => SettingsControls.SearxngUrlForm(state, ctx.App.Status, ctx.App.LastRejection)));
        }

        return new SettingsGroupModel("web-search", "Web search", rows,
            Description: "Choose how Ino searches the web. External pages and MCP results are fenced as untrusted content.");
    }

    public static SettingsGroupModel SearchKeysGroup(ModelsBillingSettingsState state)
    {
        var braveConfigured = SettingsProviderProjection.IsSecretConfigured(state, "BRAVE_API_KEY");
        var tavilyConfigured = SettingsProviderProjection.IsSecretConfigured(state, "TAVILY_API_KEY");
        return new SettingsGroupModel("search-keys", "Search API keys",
        [
            new SettingsRowModel("web:brave", "Brave Search", "BRAVE_API_KEY · ≈ $5 / 1k",
                Control: _ => StatusPill(braveConfigured ? StatusKind.Done : StatusKind.Idle, braveConfigured ? "Configured" : "Not set")),
            new SettingsRowModel("web:tavily", "Tavily", "TAVILY_API_KEY · 1k free / month",
                Control: _ => StatusPill(tavilyConfigured ? StatusKind.Done : StatusKind.Idle, tavilyConfigured ? "Configured" : "Not set")),
            new SettingsRowModel("web:manage", "Keys & MCP",
                Below: _ => OverflowSafeActionRow(
                [
                    SoftButton("API keys & vault", Icons.KeyRound)
                        .Key("models:open-keys")
                        .Small()
                        .Sends(new SettingsNavigate("keys"))
                        .ToNode(),
                    SoftButton("Manage MCP servers", "plug")
                        .Key("models:open-connections")
                        .Small()
                        .Sends(new SettingsNavigate("connections"))
                        .ToNode(),
                ], maxVisible: 2, automationName: "Keys and MCP actions")),
        ]);
    }

    public static SettingsPageModel KeysPage(SettingsContext context)
    {
        var state = context.App.Models;
        var keyRows = ProviderCredentialCatalog.All.Select(provider =>
        {
            var source = ProviderCredentialCatalog.ResolveSource(state, provider);
            var (statusKind, statusLabel) = source switch
            {
                CredentialSource.Vault => (StatusKind.Done, "Saved in vault"),
                CredentialSource.WorkspaceManaged => (StatusKind.Done, "Workspace managed"),
                _ => (StatusKind.Idle, "Not set"),
            };

            return new SettingsRowModel(
                $"keys:{provider.SecretName}",
                provider.DisplayName,
                provider.ModelsSummary,
                Control: _ => StatusPill(statusKind, statusLabel),
                Below: ctx => SettingsControls.ProviderKeyInlineForm(
                    ctx.Children,
                    state,
                    provider,
                    hasVaultKey: source == CredentialSource.Vault));
        }).ToArray();

        var vaultItems = state.ExternalVaults ?? [];
        var connectedVaults = vaultItems.Count(static v => v.Connected);
        var configuredCount = ProviderCredentialCatalog.All.Count(p => ProviderCredentialCatalog.ResolveSource(state, p) != CredentialSource.Unset);
        var pinEntries = context.App.PinVaultSnapshot?.Entries ?? [];
        var unlockedPinCount = pinEntries.Count(static e => e.UnlockedInRam);
        var pinUnlocked = pinEntries.Length > 0 && unlockedPinCount == pinEntries.Length;

        var summaryGrid = new SettingsCustomField(_ => VStack(Space.Md)[
            Grid(3, Space.Sm)[
                MetricTile("keys-configured", "settings", "Configured Keys", $"{configuredCount}/{ProviderCredentialCatalog.All.Length}", delta: "7 supported providers", deltaTone: configuredCount > 0 ? "done" : "neutral", statusLabel: configuredCount > 0 ? "Ready" : "Unset", statusTone: configuredCount > 0 ? "done" : "neutral"),
                MetricTile("keys-pin-custody", "settings", "PIN Vault Custody", pinEntries.Length > 0 ? $"{unlockedPinCount}/{pinEntries.Length} RAM" : "Sealed", delta: "secret:// isolation", deltaTone: pinUnlocked ? "done" : "accent", statusLabel: pinUnlocked ? "Unlocked" : "Protected", statusTone: pinUnlocked ? "done" : "accent"),
                MetricTile("keys-external-vaults", "settings", "External Vaults", $"{connectedVaults}", delta: "1Password · Vaultwarden", deltaTone: connectedVaults > 0 ? "done" : "neutral", statusLabel: connectedVaults > 0 ? "Linked" : "Optional", statusTone: connectedVaults > 0 ? "done" : "neutral")
            ],
            VaultCustodyPrompt(
                "Personal encrypted PIN vault",
                "All 7 provider credentials seal directly into your encrypted brain vault via control.form; secret values never return to the UI.",
                secretName: "PROVIDER_API_KEYS",
                isUnlocked: pinUnlocked,
                keyPrefix: "keys-pin-custody")
        ]);

        var vaultRows = new List<SettingsRowModel>
        {
            new(
                "keys:seal-custom-secret",
                "Personal encrypted vault",
                "Seal any custom secret or token directly into your brain vault; apps only ever receive its secret:// reference.",
                Control: _ => SoftButton("Seal custom secret", Icons.KeyRound)
                    .Key("keys:open-secret-vault")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, "os://window/secure")),
            new(
                "keys:external-vault",
                "External credential vault",
                connectedVaults > 0
                    ? $"{connectedVaults} provider(s) linked; item references resolve at use."
                    : "Link 1Password Connect or Vaultwarden on the Vault page.",
                Control: _ => SoftButton("Open vault", Icons.KeyRound)
                    .Key("keys:open-vault")
                    .Small()
                    .Sends(new SettingsNavigate(VaultSection.SectionId))),
        };
        foreach (var vault in vaultItems.Where(static v => v.Items.Count > 0))
        {
            IReadOnlyList<string>[] itemTable = [.. vault.Items.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            vaultRows.Add(new SettingsRowModel(
                $"keys:vault-table:{vault.Provider}",
                $"{vault.Title} items",
                Custom: new SettingsCustomField(_ => Table($"{vault.Title} items", ["Item", "Vault", "Category"], itemTable))));
        }

        return new SettingsPageModel(
            "keys",
            "API keys",
            "Use your own provider keys in your encrypted vault, seal custom secrets, or link 1Password Connect / Vaultwarden.",
            [
                new SettingsGroupModel("vault-keys", "Provider keys", keyRows),
                new SettingsGroupModel("credential-vault", "Secret vault", vaultRows),
            ],
            Leading: [summaryGrid]);
    }
}
