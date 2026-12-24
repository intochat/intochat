using IntoChat.Contracts;
using IntoChat.Modules.Tools;

namespace Zaneris.Passenger;

[GenerateSerializer, Alias("passenger.session")]
public sealed record PassengerSession(
    [property: Id(0)] string Version,
    [property: Id(1)] string ExecutablePath,
    [property: Id(2)] string WorkspacePath,
    [property: Id(3)] string McpKey,
    [property: Id(4)] bool Connected,
    [property: Id(5)] int ToolCount);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IPassengerIde : Orleans.IGrainWithStringKey
{
    const string TypeName = "passenger.ide";
    const string DefaultKey = "passenger";
    const string McpConnectionName = "passenger";
    const string PinnedVersion = "v0.5.8";

    [Orleans.ResponseTimeout("00:05:00")]
    Task<PassengerSession> Open(string? workspacePath = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.ResponseTimeout("00:02:00")]
    Task<IReadOnlyList<ToolDescriptor>> ListTools(string? filter = null, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:05:00")]
    Task<ToolResult> RunTool(string toolName, string argsJson = "{}", CancellationToken ct = default);
}
