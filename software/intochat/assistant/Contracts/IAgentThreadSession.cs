using IntoChat.Access;

namespace IntoChat.Software.Assistant.Contracts;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IAgentThreadSession : INeuron
{
    const string TypeName = "os.ai.session";

    Task<string?> ReadSessionJsonAsync(CancellationToken ct = default);

    Task SaveSessionJsonAsync(string sessionJson, CancellationToken ct = default);

    Task ClearSessionAsync(CancellationToken ct = default);
}
