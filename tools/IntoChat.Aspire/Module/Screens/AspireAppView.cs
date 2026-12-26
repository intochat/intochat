using System.Globalization;
using IntoChat.Rules;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;

namespace IntoChat.Aspire.Screens;

internal static class AspireAppView
{
    public static Node RenderShell(AspireAppState state, Rejected? lastRejection)
    {
        ArgumentNullException.ThrowIfNull(state);
        var obs = state.Observatory;
        var (osAState, osBState) = AspireObservatorySnapshot.ParseReplicaPair(obs.ReplicaStatus, obs.ActiveReplica);
        var giSummary = string.Create(CultureInfo.InvariantCulture, $"S1 {obs.System1OffloadPercent:0.#}% · D_B {obs.FractalDimension:0.##} · {obs.PromotedRuleCount} rule(s) · {obs.KnotCount} knot(s)");
        var pinSummary = obs.PinVaultTotalCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{obs.PinVaultStatus} ({obs.PinVaultUnlockedCount}/{obs.PinVaultTotalCount})")
            : obs.PinVaultStatus;

        return Ui.VStack(
            Space.Md,
            Ui.HStack(
                Space.Sm,
                Ui.Heading("Aspire Observatory", 2, state.Status),
                lastRejection is not null
                    ? Ui.StatusPill(StatusKind.Error, string.Join(", ", lastRejection.Rules))
                    : Ui.StatusPill(state.IsConfiguredEndpoint ? StatusKind.Done : StatusKind.Idle, state.EndpointBadge),
                Ui.Button("aspire:reload", "Reload", new AspireReload(), ButtonVariant.Secondary, Icons.RefreshCw, small: true),
                Ui.Button("aspire:refresh-observatory", "Refresh Stats", new AspireRefreshObservatory(), ButtonVariant.Ghost, Icons.Sparkles, small: true)),
            Ui.Grid(
                4,
                Space.Sm,
                Ui.Panel("aspire-s1", Ui.Heading(string.Create(CultureInfo.InvariantCulture, $"{obs.System1OffloadPercent:0.#}%"), 3, $"D_B {obs.FractalDimension:0.##}"), title: "System 1 Offload"),
                Ui.Panel("aspire-replicas", Ui.Heading($"{osAState} / {osBState}", 3, obs.ActiveReplica), title: "Kernel Replicas"),
                Ui.Panel("aspire-pinvault", Ui.Heading(pinSummary, 3, obs.PinVaultStatus), title: "Pin Vault"),
                Ui.Panel("aspire-pool", Ui.Heading(obs.PoolConnected ? $"{obs.ActiveCompartments} active" : "Offline", 3, $"{obs.ParkedCompartments} parked"), title: "Operator Pool")),
            Ui.Panel(
                "aspire:connect",
                title: "Connect .NET Aspire Dashboard",
                child: Ui.HStack(
                    Space.Sm,
                    Ui.TextBox("aspire:url-input", "Aspire Dashboard URL", new AspireConnect(), value: state.BaseUrl, placeholder: AspireAppState.DefaultBaseUrl),
                    Ui.Button("aspire:connect-submit", "Connect Aspire", new AspireConnect(state.BaseUrl), ButtonVariant.Primary, "plug", small: true))),
            Ui.DataTable(
                "Sovereign Kernel Observatory",
                ["Metric", "Value"],
                [
                    ["GI Resonance", giSummary],
                    ["Kernel Replicas", $"os-a: {osAState} · os-b: {osBState}"],
                    ["Pin Vault", pinSummary],
                    ["Operator Pool", obs.PoolLimitFormatted()],
                    ["CI Runner Pool", obs.CiRunnersFormatted()],
                ]));
    }
}
