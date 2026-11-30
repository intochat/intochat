using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Apps.Flows;

// The external engineering harnesses (claude and codex CLIs) this installation can run behind the workbench's RunExternalHarness, keyed by the EngineeringHarnessKind each one declares, so a harness
// can never sit under a key that disagrees with its own kind. The built-in CLI harnesses come first; a harness registered as
// IEngineeringHarness replaces the built-in of its kind (a host or a fact supplying its own). The InoNative kind is the @engineer specialist
// itself, so it has no harness here unless a host registers one.
internal sealed class EngineeringHarnesses
{
    private readonly Dictionary<EngineeringHarnessKind, IEngineeringHarness> _byKind = [];

    public EngineeringHarnesses(
        IWorktreeRoslyn roslyn,
        IEnumerable<IEngineeringHarness> registered,
        IConfinedProcessRunner? confinedRunner = null,
        IConfiguration? configuration = null)
        : this([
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
