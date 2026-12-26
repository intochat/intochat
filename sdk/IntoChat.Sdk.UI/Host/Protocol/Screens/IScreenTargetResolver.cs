using IntoChat.Sdk.UI.Host.Views;
namespace IntoChat.Sdk.UI.Host.Protocol.Screens;

public sealed record ScreenTarget(NeuronId ScreenId, string Kind);

public interface IScreenTargetResolver
{
    const string ConfirmationsKind = "confirmations";
    const string CompiledScreenKind = "screen";
    const string AgentAppKind = "agent";
    const string UnitKind = "unit";
    const string ViewKind = "view";

    Task<ScreenTarget?> ResolveAsync(BrainId brainId, string appName, CancellationToken ct = default);
}
