using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Legacy sandbox signal router contract retained only for compile-time compatibility with
/// app package installation; behavior signal routing now uses <c>IBehaviorHost</c> and <c>IHeldSynapses</c>.
/// </summary>
[Shared]
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
internal interface ISandboxSignalRouter
{
    const string TypeName = "apps.sandbox-router";
    const string DefaultKey = "default";

    static NeuronId Key(string brainId) => new(new BrainId(brainId), TypeName, DefaultKey);

    Task BindSignalsAsync(string[] signals, CancellationToken cancellationToken = default);
}
