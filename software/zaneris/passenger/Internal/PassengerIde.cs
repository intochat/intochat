using Orleans.Runtime;
using Zaneris.Software.Passenger.Contracts;

namespace Zaneris.Software.Passenger.Internal;

[GenerateSerializer]
internal sealed class PassengerIdeState
{
    [Id(0)] public List<PassengerSymbolDto> Symbols { get; set; } = [];
    [Id(1)] public List<PassengerDiagnosticDto> Diagnostics { get; set; } = [];
}

[GrainType(IPassengerIde.TypeName)]
internal sealed class PassengerIde(
    [PersistentState("passenger-ide", "brain-state")] IPersistentState<PassengerIdeState> state)
    : Neuron<PassengerIdeState>(state), IPassengerIde
{
    public async Task IndexSymbolAsync(PassengerSymbolDto symbol, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        State.Symbols.Add(symbol);
        await Store(State);
    }

    public Task<PassengerSymbolDto[]> FindSymbolsAsync(string query, CancellationToken ct = default)
    {
        var matches = State.Symbols
            .Where(s => s.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return Task.FromResult(matches);
    }

    public Task<PassengerDiagnosticDto[]> GetDiagnosticsAsync(string projectPath, CancellationToken ct = default)
    {
        var matches = State.Diagnostics
            .Where(d => d.FilePath.StartsWith(projectPath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return Task.FromResult(matches);
    }
}
