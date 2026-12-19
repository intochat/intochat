using DigitalBrain.Contracts;

namespace DigitalBrain.Units;

internal static class DeploymentValidator
{
    public static async Task<DeployOutcome> RebindAsync(
        IInstalls installs,
        StoredBuild build,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings,
        CancellationToken ct)
    {
        var (wanted, changed) = await CollectDesiredBindingsAsync(installs, build, bindings, ct).ConfigureAwait(true);
        if (!changed) { return new DeployOutcome(DeployStatus.Unchanged, build.Ref.Hash, [], new Dictionary<string, InstallOutcome>(), null); }
        foreach (var (alias, aliasBindings) in wanted)
        {
            var problem = await installs.Validate(new InstallRequest(alias, aliasBindings), ct).ConfigureAwait(true);
            if (problem is not null)
            {
                return DeployOutcome.Refused(build.Ref.Hash, new Dictionary<string, InstallOutcome>(), new DeploymentRefusals.BindingsRefused(alias, problem));
            }
        }
        return await ApplyBindingsAsync(installs, build, wanted, ct).ConfigureAwait(true);
    }

    private static async Task<(Dictionary<string, IReadOnlyDictionary<string, string>> Wanted, bool Changed)> CollectDesiredBindingsAsync(
        IInstalls installs, StoredBuild build, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindings, CancellationToken ct)
    {
        var wanted = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var changed = false;
        foreach (var alias in build.Aliases)
        {
            var consent = await installs.Describe(alias, ct).ConfigureAwait(true);
            var stored = consent?.Bindings ?? new Dictionary<string, string>(StringComparer.Ordinal);
            if (bindings.TryGetValue(alias, out var given) && !SameBindings(given, stored))
            {
                wanted[alias] = given;
                changed = true;
            }
            else { wanted[alias] = stored; }
        }
        return (wanted, changed);
    }

    private static async Task<DeployOutcome> ApplyBindingsAsync(
        IInstalls installs, StoredBuild build, Dictionary<string, IReadOnlyDictionary<string, string>> wanted, CancellationToken ct)
    {
        var outcomes = new Dictionary<string, InstallOutcome>(StringComparer.Ordinal);
        foreach (var (alias, aliasBindings) in wanted)
        {
            var outcome = await installs.Install(new InstallRequest(alias, aliasBindings), ct).ConfigureAwait(true);
            outcomes[alias] = outcome;
            if (outcome.Status is InstallStatus.Refused or InstallStatus.Denied)
            {
                return DeployOutcome.Refused(build.Ref.Hash, outcomes, new DeploymentRefusals.InstallRefused(alias, outcome.Reason));
            }
        }
        return new DeployOutcome(DeployStatus.Deployed, build.Ref.Hash, [], outcomes, null);
    }

    public static async Task<List<string>> FindNeedsDiffAsync(DeploymentState state, StoredBuild build, IInstalls installs, CancellationToken ct)
    {
        var needsDiff = new List<string>();
        foreach (var alias in build.Aliases)
        {
            var consent = await installs.Describe(alias, ct).ConfigureAwait(true);
            if (state.Live is not null && consent is not null && build.NeedsHashes.TryGetValue(alias, out var expected)
                && !string.Equals(consent.NeedsHash, expected, StringComparison.Ordinal))
            {
                needsDiff.Add(alias);
            }
        }
        return needsDiff;
    }

    public static Dictionary<string, string> CollectPendingPlans(List<string> needsDiff, Dictionary<string, InstallOutcome> installOutcomes)
    {
        var pendingPlans = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var alias in needsDiff)
        {
            if (installOutcomes.TryGetValue(alias, out var outcome) && outcome.Status == InstallStatus.Pending && outcome.Reason is not null)
            {
                pendingPlans[alias] = outcome.Reason;
            }
        }
        return pendingPlans;
    }

    private static bool SameBindings(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
    {
        if (a.Count != b.Count) { return false; }
        foreach (var (k, v) in a)
        {
            if (!b.TryGetValue(k, out var bv) || !string.Equals(v, bv, StringComparison.Ordinal)) { return false; }
        }
        return true;
    }
}
