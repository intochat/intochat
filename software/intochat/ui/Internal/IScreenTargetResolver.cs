using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
namespace IntoChat.Software.UI.Internal;

internal sealed record ScreenTarget(NeuronId ScreenId, string Kind);

internal interface IScreenTargetResolver
{
    const string ConfirmationsKind = "confirmations";
    const string CompiledScreenKind = "screen";
    const string AgentAppKind = "agent";
    const string UnitKind = "unit";
    const string ViewKind = "view";

    Task<ScreenTarget?> ResolveAsync(BrainId brainId, string appName, CancellationToken ct = default);
}
