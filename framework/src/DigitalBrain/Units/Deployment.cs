using DigitalBrain.Rules;
using System.Text.Json.Serialization;

namespace DigitalBrain.Units;

public readonly record struct BuildRef(string SourceKey, string Hash);

public sealed record BuildImage(
    BuildRef Ref,
    string AssemblyName,
    byte[] Assembly,
    byte[] Symbols,
    string? ContractAbiHash = null);

public sealed record StoredBuild(
    BuildImage Image,
    IReadOnlyDictionary<string, string> Files,
    byte[]? Icon,
    IReadOnlyList<string> Aliases,
    IReadOnlyDictionary<string, string> NeedsHashes,
    string? RebuildReason = null)
{
    public const string ContractAbiChanged = "contract-abi-changed";

    public BuildRef Ref => Image.Ref;

    public string? StaleAgainst(string currentContractAbiHash)
    {
        ArgumentNullException.ThrowIfNull(currentContractAbiHash);
        if (RebuildReason is not null)
        {
            return RebuildReason;
        }

        return string.Equals(Image.ContractAbiHash, currentContractAbiHash, StringComparison.Ordinal)
            ? null
            : ContractAbiChanged;
    }

    public bool IsFreshFor(string currentContractAbiHash) => StaleAgainst(currentContractAbiHash) is null;
}

public sealed record StagedBuild(
    StoredBuild Build,
    IReadOnlyDictionary<string, string> Waiting);

public enum UnitView
{
    Live,

    Proposed,
}

public sealed record UnitSourceView(
    string SourceKey,
    string Hash,
    IReadOnlyDictionary<string, string> Files,
    byte[]? Icon,
    IReadOnlyList<string> Aliases,
    DateTimeOffset DeployedAt,
    string? RebuildReason = null);

public sealed record DeploymentState(
    StoredBuild? Live,
    StagedBuild? Staged,
    DateTimeOffset At)
{
    public DeploymentState() : this(null, null, default) { }

    public bool ReadyToPromote => Staged is { Waiting.Count: 0 };

    public BuildRef? Ref(UnitView view) =>
        view == UnitView.Proposed && Staged is { } staged ? staged.Build.Ref : Live?.Ref;

    public DeploymentState Propose(StoredBuild build, IEnumerable<string> needsDiff)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(needsDiff);
        var initialWaiting = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var alias in needsDiff)
        {
            initialWaiting[alias] = string.Empty;
        }
        return this with { Staged = new StagedBuild(build, initialWaiting) };
    }

    public DeploymentState Asked(IReadOnlyDictionary<string, string> plans)
    {
        ArgumentNullException.ThrowIfNull(plans);
        if (Staged is not { } staged) { return this; }
        var waiting = staged.Waiting.Keys
            .Where(plans.ContainsKey)
            .ToDictionary(alias => alias, alias => plans[alias], StringComparer.Ordinal);
        return this with { Staged = staged with { Waiting = waiting } };
    }

    public Outcome<DeploymentState> Approve(string alias, string needsHash)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(needsHash);
        if (Staged is not { } staged) { return new DeploymentRefusals.NothingStaged(); }
        if (!staged.Waiting.ContainsKey(alias)) { return new DeploymentRefusals.NotWaiting(alias); }
        if (staged.Build.NeedsHashes.TryGetValue(alias, out var expected) && !string.Equals(expected, needsHash, StringComparison.Ordinal))
        {
            return new DeploymentRefusals.NeedsChanged(alias, expected, needsHash);
        }
        var nextWaiting = new Dictionary<string, string>(staged.Waiting, StringComparer.Ordinal);
        nextWaiting.Remove(alias);
        return new Transition<DeploymentState>(this with { Staged = staged with { Waiting = nextWaiting } });
    }

    public Outcome<DeploymentState> Deny(string alias, string planId)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(planId);
        if (Staged is not { } staged) { return new DeploymentRefusals.NothingStaged(); }
        if (!staged.Waiting.TryGetValue(alias, out var plan)) { return new DeploymentRefusals.NotWaiting(alias); }
        return string.Equals(plan, planId, StringComparison.Ordinal)
            ? new Transition<DeploymentState>(Supersede())
            : new DeploymentRefusals.PlanMismatch(alias, plan, planId);
    }

    public DeploymentState Supersede() => Staged is null ? this : this with { Staged = null };

    public Outcome<DeploymentState> Promote(DateTimeOffset now) => Staged is { } staged
        ? new Transition<DeploymentState>(new DeploymentState(Live: staged.Build with { RebuildReason = null }, Staged: null, At: now))
        : new DeploymentRefusals.NothingStaged();

    public DeploymentState Refuse(string hash, string reason)
    {
        ArgumentNullException.ThrowIfNull(hash);
        var state = this;
        if (state.Live is not null && string.Equals(state.Live.Ref.Hash, hash, StringComparison.Ordinal))
        {
            state = state with { Live = state.Live with { RebuildReason = reason } };
        }
        if (state.Staged is not null && string.Equals(state.Staged.Build.Ref.Hash, hash, StringComparison.Ordinal))
        {
            state = state with { Staged = null };
        }
        return state;
    }

    public (DeploymentState State, string Reason)? MarkStale(string currentContractAbiHash)
    {
        ArgumentNullException.ThrowIfNull(currentContractAbiHash);
        if (Live is not { } live || live.StaleAgainst(currentContractAbiHash) is not { } stale)
        {
            return null;
        }

        return live.RebuildReason is not null
            ? (this, live.RebuildReason)
            : (this with { Live = live with { RebuildReason = stale } }, stale);
    }

    public DeploymentState Retire() => Live is null && Staged is null ? this : new();
}
