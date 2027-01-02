using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace Zaneris.Software.Passenger.Contracts;

public sealed class PassengerOptions
{
    /// <summary>The solution folder Passenger works in. When empty, the IntoChat checkout of a development run.</summary>
    public string DefaultWorkspaceRoot { get; set; } = string.Empty;
}

[GenerateSerializer, Immutable, Alias("passenger.session")]
public sealed record PassengerSession(
    [property: Id(0)] string Version,
    [property: Id(1)] string WorkspacePath,
    [property: Id(2)] bool Connected,
    [property: Id(3)] int ToolCount);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IPassengerIde : INeuron
{
    const string TypeName = "passenger.ide";
    const string DefaultKey = "passenger";

    /// <summary>Starts Passenger over a folder and keeps using that folder; without one, over the folder it used last.</summary>
    [Orleans.ResponseTimeout("00:10:00")]
    Task<PassengerSession> OpenAsync(string? workspacePath = null, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:10:00")]
    Task<ToolDescriptor[]> ListToolsAsync(CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:10:00")]
    Task<ToolResult> RunToolAsync(string tool, string argumentsJson = "{}", CancellationToken ct = default);
}
