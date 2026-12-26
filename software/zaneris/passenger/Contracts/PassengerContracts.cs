using Orleans.Concurrency;

namespace Zaneris.Software.Passenger.Contracts;

public sealed class PassengerOptions
{
    public string DefaultWorkspaceRoot { get; set; } = ".";
}

[GenerateSerializer, Immutable, Alias("passenger.symbol.dto")]
public sealed record PassengerSymbolDto(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] string FilePath,
    [property: Id(3)] int Line);

[GenerateSerializer, Immutable, Alias("passenger.diagnostic.dto")]
public sealed record PassengerDiagnosticDto(
    [property: Id(0)] string Severity,
    [property: Id(1)] string Code,
    [property: Id(2)] string Message,
    [property: Id(3)] string FilePath);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IPassengerIde : INeuron
{
    const string TypeName = "passenger.ide";

    Task IndexSymbolAsync(PassengerSymbolDto symbol, CancellationToken ct = default);

    [ReadOnly]
    Task<PassengerSymbolDto[]> FindSymbolsAsync(string query, CancellationToken ct = default);

    [ReadOnly]
    Task<PassengerDiagnosticDto[]> GetDiagnosticsAsync(string projectPath, CancellationToken ct = default);
}
