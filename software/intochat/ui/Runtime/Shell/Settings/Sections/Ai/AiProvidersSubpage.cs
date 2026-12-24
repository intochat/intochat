using IntoChat.Capabilities.Connections;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Modules.AI.Connections;
using IntoChat.Modules.Web;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Settings.Sections;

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
            rows.Add(new SettingsRowModel($"models:node:{node.ConnectionId}", node.Title, $"{node.Endpoint} · {node.Capabilities}",
                Control: _ => new ActionRowNode([
                    StatusPill(kind, badge),
                    Kit.Button("Probe", new SettingsProbeConnection(IInferenceConnection.ConnectorId, node.ConnectionId), ButtonVariant.Soft, Icons.RefreshCw, $"models:node-probe:{node.ConnectionId}", small: true),
                    Kit.Button("Disconnect", new SettingsDisconnectConnection(IInferenceConnection.ConnectorId, node.ConnectionId), ButtonVariant.DangerSecondary, Icons.Trash2, $"models:node-disconnect:{node.ConnectionId}", small: true),
                ], MaxVisible: 3, AutomationName: $"{node.Title} node actions")));
        }

        rows.Add(new SettingsRowModel("models:node:add", "Connect NVIDIA DGX Spark or OpenAI-compatible server",
            "Attach vLLM, NVIDIA NIM / Riva, Ollama, or llama.cpp over LAN or Sovereign WireGuard with an optional vault-sealed Bearer key.",
            Below: ctx => SettingsControls.InferenceNodeAddFormControl(ctx.Children, state)));

        return new SettingsGroupModel("inference-nodes", "Cluster & LAN inference nodes (DGX Spark · vLLM · NIM)", rows,
            Description: "Probe discovers /v1/models (including newly fine-tuned LoRA adapters) and makes them available across Chat, Think, Embed, Hear, and Speak.");
    }

    public static SettingsGroupModel ProvidersGroup(ModelsBillingSettingsState state)
    {
        var providers = state.Providers is { Length: > 0 } ? state.Providers : SettingsProviderProjection.DefaultProviders(state);
        var hardwareLine = !state.IsCloudTopology && state.Device is { Hardware: { } hw } ? SettingsProviderProjection.FormatHardwareLine(hw) : null;
        var rows = new List<SettingsRowModel>(providers.Length + 1);
        if (!string.IsNullOrWhiteSpace(hardwareLine)) { rows.Add(new SettingsRowModel("models:hardware", "This PC", hardwareLine)); }

        foreach (var provider in providers)
        {
            var isReady = provider.Status.StartsWith("Ready", StringComparison.Ordinal);
            var credDesc = ProviderCredentialCatalog.All.FirstOrDefault(c => string.Equals(c.Id, provider.Provider.ToString(), StringComparison.OrdinalIgnoreCase));
            var source = credDesc is not null ? ProviderCredentialCatalog.ResolveSource(state, credDesc) : CredentialSource.Unset;
            rows.Add(new SettingsRowModel($"models:provider:{provider.Label}", provider.Label, credDesc?.ModelsSummary,
                Control: _ => StatusPill(isReady ? StatusKind.Done : StatusKind.Idle, provider.Status),
                Below: credDesc is not null ? ctx => SettingsControls.ProviderKeyInlineForm(ctx.Children, state, credDesc, hasVaultKey: source == CredentialSource.Vault) : null,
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
                    new(nameof(SearchProvider.Off), "Off"),
                    new(nameof(SearchProvider.Free), "Free (SearXNG / DuckDuckGo) — built-in, zero key"),
                    new(nameof(SearchProvider.Searxng), "SearXNG — free"),
                    new(nameof(SearchProvider.Brave), "Brave — ≈ $5 / 1k"),
                    new(nameof(SearchProvider.Tavily), "Tavily — 1k free / month"),
                    new(nameof(SearchProvider.Native), "Chat model's own search — billed by the provider"),
                ])),
        };
        if (string.Equals(selectedProvider, nameof(SearchProvider.Searxng), StringComparison.OrdinalIgnoreCase))
        {
            rows.Add(new SettingsRowModel("web:searxng-url", "SearXNG endpoint", Below: ctx => SettingsControls.SearxngUrlForm(state, ctx.App.Status, ctx.App.LastRejection)));
        }

        return new SettingsGroupModel("web-search", "Web search", rows,
            Description: "Choose how Ino searches the web. External pages and MCP results are fenced as untrusted content.");
    }

    public static SettingsGroupModel SearchKeysGroup(ModelsBillingSettingsState state)
    {
        var brave = SettingsProviderProjection.IsSecretConfigured(state, "BRAVE_API_KEY");
        var tavily = SettingsProviderProjection.IsSecretConfigured(state, "TAVILY_API_KEY");
        return new SettingsGroupModel("search-keys", "Search API keys", [
            new("web:brave", "Brave Search", "BRAVE_API_KEY · ≈ $5 / 1k", Control: _ => StatusPill(brave ? StatusKind.Done : StatusKind.Idle, brave ? "Configured" : "Not set")),
            new("web:tavily", "Tavily", "TAVILY_API_KEY · 1k free / month", Control: _ => StatusPill(tavily ? StatusKind.Done : StatusKind.Idle, tavily ? "Configured" : "Not set")),
            new("web:manage", "Keys & MCP", Below: _ => new ActionRowNode([
                Kit.Button("API keys & vault", new SettingsNavigate("keys"), ButtonVariant.Soft, Icons.KeyRound, "models:open-keys", small: true),
                Kit.Button("Manage MCP servers", new SettingsNavigate("connections"), ButtonVariant.Soft, "plug", "models:open-connections", small: true),
            ], MaxVisible: 2, AutomationName: "Keys and MCP actions")),
        ]);
    }

    public static SettingsPageModel KeysPage(SettingsContext context)
    {
        var state = context.App.Models;
        var keyRows = BuildProviderKeyRows(state);
        var vaultItems = state.ExternalVaults ?? [];
        var vaultRows = BuildSecretVaultRows(vaultItems);
        return new SettingsPageModel("keys", "API keys",
            "Use your own provider keys in your encrypted vault, seal custom secrets, or link 1Password Connect / Vaultwarden.",
            [new SettingsGroupModel("vault-keys", "Provider keys", keyRows), new SettingsGroupModel("credential-vault", "Secret vault", vaultRows)],
            Leading: [BuildKeysSummaryField(context, state, vaultItems)]);
    }

    private static SettingsRowModel[] BuildProviderKeyRows(ModelsBillingSettingsState state) =>
    [
        .. ProviderCredentialCatalog.All.Select(provider =>
        {
            var source = ProviderCredentialCatalog.ResolveSource(state, provider);
            var (kind, label) = source switch
            {
                CredentialSource.Vault => (StatusKind.Done, "Saved in vault"),
                CredentialSource.WorkspaceManaged => (StatusKind.Done, "Workspace managed"),
                _ => (StatusKind.Idle, "Not set"),
            };
            return new SettingsRowModel($"keys:{provider.SecretName}", provider.DisplayName, provider.ModelsSummary,
                Control: _ => StatusPill(kind, label),
                Below: ctx => SettingsControls.ProviderKeyInlineForm(ctx.Children, state, provider, hasVaultKey: source == CredentialSource.Vault));
        }),
    ];

    private static SettingsCustomField BuildKeysSummaryField(SettingsContext context, ModelsBillingSettingsState state, IReadOnlyList<CredentialVaultStatus> vaultItems)
    {
        var connectedVaults = vaultItems.Count(static v => v.Connected);
        var configuredCount = ProviderCredentialCatalog.All.Count(p => ProviderCredentialCatalog.ResolveSource(state, p) != CredentialSource.Unset);
        var pinEntries = context.App.PinVaultSnapshot?.Entries ?? [];
        var unlockedPinCount = pinEntries.Count(static e => e.UnlockedInRam);
        var pinUnlocked = pinEntries.Length > 0 && unlockedPinCount == pinEntries.Length;
        return new SettingsCustomField(_ => VStack(
            Space.Md,
            Grid(
                3,
                Space.Sm,
                new MetricTileNode("keys-configured", "settings", "Configured Keys", $"{configuredCount}/{ProviderCredentialCatalog.All.Length}", Delta: "7 supported providers", DeltaTone: configuredCount > 0 ? "done" : "neutral", StatusLabel: configuredCount > 0 ? "Ready" : "Unset", StatusTone: configuredCount > 0 ? "done" : "neutral"),
                new MetricTileNode("keys-pin-custody", "settings", "PIN Vault Custody", pinEntries.Length > 0 ? $"{unlockedPinCount}/{pinEntries.Length} RAM" : "Sealed", Delta: "secret:// isolation", DeltaTone: pinUnlocked ? "done" : "accent", StatusLabel: pinUnlocked ? "Unlocked" : "Protected", StatusTone: pinUnlocked ? "done" : "accent"),
                new MetricTileNode("keys-external-vaults", "settings", "External Vaults", $"{connectedVaults}", Delta: "1Password · Vaultwarden", DeltaTone: connectedVaults > 0 ? "done" : "neutral", StatusLabel: connectedVaults > 0 ? "Linked" : "Optional", StatusTone: connectedVaults > 0 ? "done" : "neutral")),
            VaultCustodyPromptView.Build("Personal encrypted PIN vault",
                "All 7 provider credentials seal directly into your encrypted brain vault via control.form; secret values never return to the UI.",
                secretName: "PROVIDER_API_KEYS", isUnlocked: pinUnlocked, keyPrefix: "keys-pin-custody")));
    }

    private static List<SettingsRowModel> BuildSecretVaultRows(IReadOnlyList<CredentialVaultStatus> vaultItems)
    {
        var connected = vaultItems.Count(static v => v.Connected);
        var rows = new List<SettingsRowModel>
        {
            new("keys:seal-custom-secret", "Personal encrypted vault", "Seal any custom secret or token directly into your brain vault; apps only ever receive its secret:// reference.",
                Control: _ => Kit.Button("Seal custom secret", new Intent(IntentKind.OpenWindow, "os://window/secure"), ButtonVariant.Soft, Icons.KeyRound, "keys:open-secret-vault", small: true)),
            new("keys:external-vault", "External credential vault", connected > 0 ? $"{connected} provider(s) linked; item references resolve at use." : "Link 1Password Connect or Vaultwarden on the Vault page.",
                Control: _ => Kit.Button("Open vault", new SettingsNavigate(VaultSection.SectionId), ButtonVariant.Soft, Icons.KeyRound, "keys:open-vault", small: true)),
        };
        foreach (var vault in vaultItems.Where(static v => v.Items.Count > 0))
        {
            IReadOnlyList<string>[] itemTable = [.. vault.Items.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            rows.Add(new SettingsRowModel($"keys:vault-table:{vault.Provider}", $"{vault.Title} items",
                Custom: new SettingsCustomField(_ => new DataTable($"{vault.Title} items", ["Item", "Vault", "Category"], itemTable))));
        }

        return rows;
    }
}
