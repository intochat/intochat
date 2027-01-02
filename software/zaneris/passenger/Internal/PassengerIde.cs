using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Orleans.Runtime;
using Zaneris.Software.Passenger.Contracts;

namespace Zaneris.Software.Passenger.Internal;

[GenerateSerializer]
internal sealed class PassengerIdeState
{
    [Id(0)] public string? Workspace { get; set; }
}

[GrainType(IPassengerIde.TypeName)]
internal sealed class PassengerIde(
    [PersistentState("passenger-workspace", "brain-state")] IPersistentState<PassengerIdeState> state,
    PassengerBinary binary,
    INeuronProxies neurons,
    IOptions<PassengerOptions> options,
    IConfiguration configuration)
    : Neuron<PassengerIdeState>(state), IPassengerIde
{
    private const string CheckoutKey = "IntoChatOS:Repositories:os";

    public async Task<PassengerSession> OpenAsync(string? workspacePath = null, CancellationToken ct = default)
    {
        var workspace = PassengerLaunch.Workspace(workspacePath, State.Workspace, options.Value.DefaultWorkspaceRoot, configuration[CheckoutKey]);
        var launch = PassengerLaunch.Over(await binary.EnsureInstalledAsync(ct), workspace);
        var connection = Connection();
        var session = await connection.ReadState(ct);
        if (!session.Connected || !string.Equals(session.Url, launch.Url, StringComparison.Ordinal))
        {
            session = await connection.ConnectServer(launch, ct);
        }

        if (!string.IsNullOrWhiteSpace(workspacePath) && !string.Equals(State.Workspace, workspace, StringComparison.Ordinal))
        {
            State.Workspace = workspace;
            await Store(State);
        }

        return new PassengerSession(PassengerRelease.Version, workspace, session.Connected, session.Tools.Length);
    }

    public async Task<ToolDescriptor[]> ListToolsAsync(CancellationToken ct = default)
    {
        await OpenAsync(ct: ct);
        return (await Connection().Tools(ct)).Tools;
    }

    public async Task<ToolResult> RunToolAsync(string tool, string argumentsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        await OpenAsync(ct: ct);
        return await Connection().Run(tool, argumentsJson, ct);
    }

    private IMcpToolConnection Connection()
        => neurons.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(Id.Brain, IPassengerIde.DefaultKey));
}
