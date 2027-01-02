using IntoChat.Sdk.Tools;
using Zaneris.Software.Passenger.Contracts;

namespace Zaneris.Software.Passenger.Internal;

internal sealed class PassengerMcpServer(INeuronProxies neurons) : ISoftwareMcpServer
{
    public string Name => IPassengerIde.DefaultKey;

    public string Title => "Passenger IDE";

    public bool RequiresLocalMachine => true;

    public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(BrainId brain, CancellationToken ct = default)
        => await Ide(brain).ListToolsAsync(ct).ConfigureAwait(false);

    public Task<ToolResult> CallToolAsync(BrainId brain, string tool, string argumentsJson = "{}", CancellationToken ct = default)
        => Ide(brain).RunToolAsync(tool, argumentsJson, ct);

    private IPassengerIde Ide(BrainId brain)
        => neurons.Get<IPassengerIde>(new NeuronId(brain, IPassengerIde.TypeName, IPassengerIde.DefaultKey));
}
