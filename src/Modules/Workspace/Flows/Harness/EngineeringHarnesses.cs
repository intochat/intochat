using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Apps.Flows;

// The engineering harnesses this installation can run, keyed by the EngineeringHarnessKind each one declares, so a harness
// can never sit under a key that disagrees with its own kind. The built-in harnesses come first; a harness registered as
// IEngineeringHarness replaces the built-in of its kind (a host or a fact supplying its own). Every engineering run, in a
// flow or on a Paired PC, asks this registry for the kind it was started with.
internal sealed class EngineeringHarnesses
{
    private readonly Dictionary<EngineeringHarnessKind, IEngineeringHarness> _byKind = [];

    public EngineeringHarnesses(
        InoNativeHarness native,
        IWorktreeRoslyn roslyn,
        IEnumerable<IEngineeringHarness> registered,
        IConfinedProcessRunner? confinedRunner = null,
        IConfiguration? configuration = null)
        : this([
            native,
            new ExternalCliHarness(EngineeringHarnessKind.ClaudeCli, confinedRunner, roslyn, configuration: configuration),
            new ExternalCliHarness(EngineeringHarnessKind.CodexCli, confinedRunner, roslyn, configuration: configuration),
            .. registered,
        ])
    {
    }

    internal EngineeringHarnesses(IEnumerable<IEngineeringHarness> harnesses)
    {
        foreach (var harness in harnesses)
        {
            _byKind[harness.Kind] = harness;
        }
    }

    public IEngineeringHarness For(EngineeringHarnessKind kind)
        => _byKind.TryGetValue(kind, out var harness)
            ? harness
            : throw new InvalidOperationException($"No engineering harness is registered for '{kind}'.");
}
