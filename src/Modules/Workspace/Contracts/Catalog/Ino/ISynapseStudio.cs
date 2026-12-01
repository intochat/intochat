using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Contracts;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Apps;

// Ino's tool over the brain's synapse host: check, deploy, retire and list compiled synapse units. A unit's alias is its source key.
[NeuronAlias("ino.synapses"), DefaultNeuronType("ino.synapses"), DefaultNeuronKey(DefaultKey)]
public interface ISynapseStudio
{
    const string DefaultKey = "ino/synapses";

    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "ino.synapses", "ino/synapses");

    // The task step capability the executor runs through Deploy: IdempotencyKey = StepKey(alias, source), Description = source.
    const string DeployCapability = "synapse.deploy";

    // The single file Deploy(alias, source) deploys.
    static IReadOnlyDictionary<string, string> SingleFile(string alias, string source) => new Dictionary<string, string>(StringComparer.Ordinal) { [$"{alias}.cs"] = source };

    // The idempotency key of a step that deploys source as alias: the same source deploys once.
    static string StepKey(string alias, string source) => StepKey(alias, SingleFile(alias, source));

    // Bindings are part of the key: the same files bound to another connection deploy again.
    static string StepKey(string alias, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string>? bindings = null)
    {
        var text = string.Concat(files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key}\0{file.Value}\0"))
            + string.Concat((bindings ?? new Dictionary<string, string>()).OrderBy(slot => slot.Key, StringComparer.Ordinal).Select(slot => $"@{slot.Key}\0{slot.Value}\0"));
        return $"{alias}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}";
    }

    // Compiles the unit with the synapse analyzers and returns their diagnostics.
    Task<InoToolResult> Check(string source);

    // Deploys a one-file unit; the text names the build hash.
    Task<InoToolResult> Deploy(string alias, string source);

    // Deploys a unit of several files, keyed by path, with its slot bindings (slot name -> connection key) for the state alias that
    // is the unit's alias. The result carries the host's install outcome per state alias: a new or changed need waits as Pending.
    Task<UnitDeployResult> DeployFiles(string alias, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> bindings);

    Task<InoToolResult> Retire(string alias);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<DigitalBrain.Units.DeployedSource[]> List();

    // The non-.cs files (spec.md, scenarios.json) the last deploy of alias carried; the host compiles every file it is given, so the
    // studio keeps them beside the source. Empty for an alias never deployed or retired.
    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<Dictionary<string, string>> Sidecars(string alias);

    // Any app in the brain may read a unit's source and sidecars: units are the person's own.
    // The files of the source the host stores for alias (its compiled .cs files); empty when nothing is stored there.
    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<Dictionary<string, string>> SourceFiles(string alias);

    // What failed in the unit lately, for a person: "<alias> has no recorded failures." or up to five lines "<time> <Method> on <cause>: <Error>: <Message>", newest last.
    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<InoToolResult> Failures(string alias);
}

// One DeployFiles outcome: Ok with the host's status and build hash, else Text is why. Installs is the host's install outcome per
// state alias (DigitalBrain.Units.InstallOutcome.Reason is the confirmation plan id while Pending).
public sealed record UnitDeployResult(bool Ok, string Text, DigitalBrain.Units.DeployStatus Status, string? Hash,
    IReadOnlyDictionary<string, DigitalBrain.Units.InstallOutcome> Installs)
{
    // A unit lands through the studio; its install outcome, not the deploy, says whether it is live. The install outcome of alias:
    // its own entry, the only entry, or Unchanged when the host installed nothing (a unit with no state alias, or a brain with no
    // installs neuron).
    public DigitalBrain.Units.InstallOutcome InstallOf(string alias)
        => Installs.TryGetValue(alias, out var own) ? own
            : Installs.Count == 1 ? Installs.Values.Single()
            : new DigitalBrain.Units.InstallOutcome(DigitalBrain.Units.InstallStatus.Unchanged, "", null);

    public static bool IsLive(DigitalBrain.Units.InstallStatus status) => status is DigitalBrain.Units.InstallStatus.Installed or DigitalBrain.Units.InstallStatus.Updated or DigitalBrain.Units.InstallStatus.Unchanged;
}

// The step keys deployed so far, each with the build hash it produced.
// Sidecars[alias][file] are the non-.cs files of alias's last deploy (added field; null in state saved before it).
public sealed record SynapseStudioState(IReadOnlyDictionary<string, string> Deployed)
{
    public SynapseStudioState() : this(new Dictionary<string, string>(StringComparer.Ordinal)) { }

    public Dictionary<string, Dictionary<string, string>>? Sidecars { get; init; }
}

[DigitalBrain.Signal("ino.synapses.changed")]
public sealed record SynapseStudioChanged(string Alias) : DigitalBrain.Signal;
