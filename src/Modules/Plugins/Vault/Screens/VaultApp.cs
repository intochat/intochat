/*
# Vault
Role: Default
Shipped: true
Operations: open, refresh

Displays connected external credential vault status (1Password Connect / Vaultwarden) and lists item metadata
(titles and categories only — never plaintext secrets) so users can bind VaultSecretRef URIs to apps and AI providers.
*/
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Plugins.Vault.Screens;

[Signal("vault.open")]
internal sealed record VaultOpen : Signal;

[Signal("vault.refresh")]
internal sealed record VaultRefresh : Signal;

internal sealed record VaultAppState(
    bool Connected,
    string Status,
    VaultItemSummary[] Items)
{
    public VaultAppState() : this(false, "No external credential vault configured.", []) { }
}

[Neuron("app.vault"), Screen("app.vault", Title = "Vault", Icon = "key-round", Category = "System")]
internal sealed class VaultApp : AggregateScreen<VaultAppState>
{
    private readonly ICredentialVault? _vault;

    public VaultApp() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public VaultApp(ICredentialVault? vault) => _vault = vault;

    [On]
    public Task Open(VaultOpen _) => RefreshAsync(CancellationToken.None);

    [On]
    public Task Refresh(VaultRefresh _) => RefreshAsync(CancellationToken.None);

    private async Task RefreshAsync(CancellationToken ct)
    {
        if (_vault is null)
        {
            await Show(new VaultAppState(false, "No external credential vault configured. Enable 1Password Connect or Vaultwarden in AppHost.", []));
            return;
        }

        var items = await _vault.ListItemsAsync(cancellationToken: ct);
        await Show(new VaultAppState(true, $"{items.Count} vault item(s) available.", [.. items]));
    }

    protected override Node Render(VaultAppState state)
    {
        var items = state.Items ?? [];
        var list = VStack(Space.Xs);
        foreach (var item in items)
        {
            list = list[Text($"{item.Title} · {item.VaultName} ({item.Category})")];
        }

        return VStack(Space.Md)[
            HeaderBar(
                "Credential Vault",
                state.Status,
                StatusPill(state.Connected ? StatusKind.Done : StatusKind.Idle, state.Connected ? "Connected" : "Unconfigured"),
                PrimaryButton("Refresh vault", Icons.RefreshCw).Key("refresh-vault").Small().Sends(new VaultRefresh())),
            list
        ];
    }
}
