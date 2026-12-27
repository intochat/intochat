using System.Globalization;
using IntoChat.Rules;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;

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

        return Layout.VStack(
            Space.Md,
            Layout.HStack(
                Space.Sm,
                new Heading("Aspire Observatory", 2, state.Status),
                lastRejection is not null
                    ? new StatusPill(StatusKind.Error, string.Join(", ", lastRejection.Rules))
                    : new StatusPill(state.IsConfiguredEndpoint ? StatusKind.Done : StatusKind.Idle, state.EndpointBadge),
                new Button("aspire:reload", "Reload", Variant: ButtonVariant.Secondary, Icon: Icons.RefreshCw).Sends(new AspireReload()).WithSize(ControlSize.Sm),
                new Button("aspire:refresh-observatory", "Refresh Stats", Variant: ButtonVariant.Ghost, Icon: Icons.Sparkles).Sends(new AspireRefreshObservatory()).WithSize(ControlSize.Sm)),
            Layout.Grid(
                4,
                Space.Sm,
                Layout.Panel("aspire-s1", new Heading(string.Create(CultureInfo.InvariantCulture, $"{obs.System1OffloadPercent:0.#}%"), 3, $"D_B {obs.FractalDimension:0.##}"), title: "System 1 Offload"),
                Layout.Panel("aspire-replicas", new Heading($"{osAState} / {osBState}", 3, obs.ActiveReplica), title: "Kernel Replicas"),
                Layout.Panel("aspire-pinvault", new Heading(pinSummary, 3, obs.PinVaultStatus), title: "Pin Vault"),
                Layout.Panel("aspire-pool", new Heading(obs.PoolConnected ? $"{obs.ActiveCompartments} active" : "Offline", 3, $"{obs.ParkedCompartments} parked"), title: "Operator Pool")),
            Layout.Panel(
                "aspire:connect",
                title: "Connect .NET Aspire Dashboard",
                child: Layout.HStack(
                    Space.Sm,
                    new TextBox("aspire:url-input", "Aspire Dashboard URL", Value: state.BaseUrl, Placeholder: AspireAppState.DefaultBaseUrl, OnSubmit: ScreenCommands.Sends(new AspireConnect())),
                    new Button("aspire:connect-submit", "Connect Aspire", Variant: ButtonVariant.Primary, Icon: "plug").Sends(new AspireConnect(state.BaseUrl)).WithSize(ControlSize.Sm))),
            new DataTable(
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
