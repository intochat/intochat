/*
# Vault
Role: Default
Shipped: true
Operations: open, refresh

Displays connected external credential vault status (1Password Connect / Vaultwarden) and lists item metadata
(titles and categories only — never plaintext secrets) so users can bind SecretRef URIs to apps and AI providers.
*/
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Vault;

[Signal("vault.open")]
public sealed record VaultOpen : Signal;

[Signal("vault.refresh")]
public sealed record VaultRefresh : Signal;

public sealed record VaultAppState(
    bool Connected,
    string Status,
    VaultItemSummary[] Items)
{
    public VaultAppState() : this(false, "No external credential vault configured.", []) { }
}

public sealed class VaultApp(ICredentialVault? vault = null) : Neuron<VaultAppState>
{
    public async Task Open(VaultOpen _, CancellationToken ct = default) => await RefreshAsync(ct);

    public async Task Refresh(VaultRefresh _, CancellationToken ct = default) => await RefreshAsync(ct);

    private async Task RefreshAsync(CancellationToken ct)
    {
        if (vault is null)
        {
            await Store(new VaultAppState(false, "No external credential vault configured. Enable 1Password Connect or Vaultwarden in AppHost.", []));
            return;
        }

        var items = await vault.ListItemsAsync(cancellationToken: ct);
        await Store(new VaultAppState(true, $"{items.Count} vault item(s) available.", [.. items]));
    }

    public static Node Render(VaultAppState state)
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
