using IntoChat.OS.Contracts;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Passenger;

[GenerateSerializer, Alias("passenger.session")]
public sealed record PassengerSession(
    [property: Id(0)] string Version,
    [property: Id(1)] string ExecutablePath,
    [property: Id(2)] string WorkspacePath,
    [property: Id(3)] string McpKey,
    [property: Id(4)] bool Connected,
    [property: Id(5)] int ToolCount);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IPassengerIde
{
    const string TypeName = "passenger.ide";
    const string DefaultKey = "passenger";
    const string McpConnectionName = "passenger";
    const string PinnedVersion = "v0.5.8";

    [CallTimeout(300_000)]
    Task<PassengerSession> Open(string? workspacePath = null, CancellationToken ct = default);

    [ReadOnlyCall, CallTimeout(120_000)]
    Task<IReadOnlyList<ToolDescriptor>> ListTools(string? filter = null, CancellationToken ct = default);

    [CallTimeout(300_000)]
    Task<ToolResult> RunTool(string toolName, string argsJson = "{}", CancellationToken ct = default);
}
