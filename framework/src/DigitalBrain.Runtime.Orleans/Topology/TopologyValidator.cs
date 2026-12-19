using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

public static class TopologyValidator
{
    public const string LocalCloudAlias = "local-cloud";
    private const string Allowed = "local, local+cloud or cloud";

    public static bool TryParse(string? value, out Topology topology, out bool isAlias, RuntimeOptions? options = null)
    {
        isAlias = false;
        topology = Topology.Local;
        var trimmed = value?.Trim();
        var bareMetalValue = (options ?? RuntimeOptions.Default).BareMetalTopologyValue;
        if (!string.IsNullOrWhiteSpace(bareMetalValue) && string.Equals(trimmed, bareMetalValue, StringComparison.OrdinalIgnoreCase))
        {
            topology = Topology.BareMetal;
            return true;
        }
        foreach (var candidate in Enum.GetValues<Topology>())
        {
            if (string.Equals(trimmed, candidate.ToConfigValue(), StringComparison.OrdinalIgnoreCase))
            {
                topology = candidate;
                return true;
            }
        }
        if (string.Equals(trimmed, LocalCloudAlias, StringComparison.OrdinalIgnoreCase))
        {
            topology = Topology.LocalCloud;
            isAlias = true;
            return true;
        }
        return false;
    }

    public static IReadOnlyList<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<RetiredSetting> retired, RuntimeOptions? options = null)
        => Evaluate(configuration, retired, options ?? RuntimeOptions.Default).Issues;

    public static IReadOnlyList<TopologyIssue> ValidateNeeds(Topology topology, Bindings bindings, IReadOnlyList<ModuleManifest> modules)
        => ValidateNeeds(topology, bindings, modules, clusterStoreRegistered: false);

    public static IReadOnlyList<TopologyIssue> ValidateNeeds(
        Topology topology, Bindings bindings, IReadOnlyList<ModuleManifest> modules, bool clusterStoreRegistered, RuntimeOptions? options = null)
    {
        options ??= RuntimeOptions.Default;
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(modules);
        var hostBound = bindings.ClusterStore == ClusterStoreBinding.HostBound;
        var issues = new List<TopologyIssue>();
        if (hostBound && !clusterStoreRegistered)
        {
            issues.Add(new TopologyIssue($"grain store {options.ClusterGrainStorage}",
                $"is host-bound under Topology={topology.ToConfigValue()} but the host registered none; call {ClusterStoreHosting.HookName} before UseTopology."));
        }
        issues.AddRange(modules
            .SelectMany(module => module.Needs.Select(need => (Module: module, Need: need)))
            .Where(entry => !bindings.Binds(entry.Need, clusterStoreRegistered, options))
            .Where(entry => !(hostBound && Bindings.IsClusterStore(entry.Need, options)))
            .Select(entry => new TopologyIssue(
                $"module {entry.Module.Id ?? "(unnamed)"}",
                $"needs {entry.Need.Kind}{(entry.Need.Name is null ? string.Empty : $"({entry.Need.Name})")}, which Topology={topology.ToConfigValue()} does not bind.")));
        return issues;
    }

    internal static (Topology? Topology, IReadOnlyList<TopologyIssue> Issues, IReadOnlyList<string> Warnings) Evaluate(
        IConfiguration configuration, IReadOnlyList<RetiredSetting> retired, RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(retired);
        var issues = new List<TopologyIssue>();
        var warnings = new List<string>();
        var retiredPresent = CollectRetiredIssues(configuration, retired, issues);
        if (!TryResolveTopology(configuration, options, retiredPresent, issues, warnings, out var topology))
        {
            return (null, issues, warnings);
        }
        ValidateCloudKeys(configuration, options, topology, issues, warnings);
        ValidateLocalCloudServer(configuration, options, topology, issues);
        return (topology, issues, warnings);
    }

    private static List<RetiredSetting> CollectRetiredIssues(
        IConfiguration configuration, IReadOnlyList<RetiredSetting> retired, List<TopologyIssue> issues)
    {
        var present = retired.Where(setting => configuration[setting.Key] is not null).ToList();
        issues.AddRange(present.Select(setting => new TopologyIssue(setting.Key, $"is retired and not read; use {setting.Replacement}.")));
        return present;
    }

    private static bool TryResolveTopology(
        IConfiguration configuration, RuntimeOptions options, List<RetiredSetting> retiredPresent,
        List<TopologyIssue> issues, List<string> warnings, out Topology topology)
    {
        var hasCloudKeys = configuration.AsEnumerable().Any(pair => pair.Value is not null
            && pair.Key.StartsWith(options.CloudSectionPrefix, StringComparison.OrdinalIgnoreCase)
            && !(options.AllowLocalCloudStorage
                && (string.Equals(pair.Key, options.CloudStorageKey, StringComparison.OrdinalIgnoreCase)
                    || pair.Key.StartsWith($"{options.CloudStorageKey}:", StringComparison.OrdinalIgnoreCase))));
        var raw = configuration[options.TopologyKey];
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (hasCloudKeys || retiredPresent.Count > 0)
            {
                issues.Add(new TopologyIssue(options.TopologyKey, $"set {options.TopologyKey} to {Allowed}; cloud or retired settings are present."));
                topology = default;
                return false;
            }
            topology = Topology.Local;
            return true;
        }
        if (!TryParse(raw, out topology, out var isAlias, options))
        {
            issues.Add(new TopologyIssue(options.TopologyKey, $"must be one of {Allowed}."));
            return false;
        }
        if (isAlias) { warnings.Add($"{options.TopologyKey} uses the deprecated spelling {LocalCloudAlias}; write local+cloud."); }
        return true;
    }

    private static void ValidateCloudKeys(
        IConfiguration configuration, RuntimeOptions options, Topology topology, List<TopologyIssue> issues, List<string> warnings)
    {
        foreach (var key in new[] { options.CloudStorageKey, options.CloudKeyVaultKey })
        {
            var set = configuration[key] is not null;
            if (set && topology != Topology.Cloud)
            {
                if (options.AllowLocalCloudStorage && key == options.CloudStorageKey) { continue; }
                issues.Add(new TopologyIssue(key, "requires Topology=cloud."));
            }
            else if (!set && topology == Topology.Cloud && key == options.CloudStorageKey)
            {
                issues.Add(new TopologyIssue(key, "is required when Topology=cloud."));
            }
            else if (!set && topology == Topology.Cloud)
            {
                warnings.Add($"{key} is unset on Topology=cloud; secrets come from the machine key. Set it in production.");
            }
        }
    }

    private static void ValidateLocalCloudServer(
        IConfiguration configuration, RuntimeOptions options, Topology topology, List<TopologyIssue> issues)
    {
        var hasServer = configuration[options.CloudServerAddressKey] is not null;
        if (hasServer && topology != Topology.LocalCloud) { issues.Add(new TopologyIssue(options.CloudServerAddressKey, "requires Topology=local+cloud.")); }
        else if (!hasServer && topology == Topology.LocalCloud) { issues.Add(new TopologyIssue(options.CloudServerAddressKey, "is required when Topology=local+cloud.")); }
    }

    public static void ThrowIfInvalid(IEnumerable<TopologyIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        var list = issues.ToList();
        if (list.Count == 0) { return; }
        throw new InvalidOperationException("The host will not start: " + string.Join("; ", list.Select(issue => issue.ToString())));
    }
}
