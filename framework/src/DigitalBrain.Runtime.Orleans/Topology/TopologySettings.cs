using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

public sealed record TopologySettings(Topology Topology, StateHome? Home, IReadOnlyList<TopologyIssue> Issues, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Issues.Count == 0;

    public static TopologySettings Parse(IConfiguration configuration, IReadOnlyList<RetiredSetting> retired, RuntimeOptions? options = null)
    {
        options ??= RuntimeOptions.Default;
        var (topology, issues, warnings) = TopologyValidator.Evaluate(configuration, retired, options);
        var all = issues.ToList();
        StateHome? home = null;
        try
        {
            home = StateHome.Resolve(configuration, options);
        }
        catch (InvalidOperationException exception)
        {
            all.Add(new TopologyIssue(options.HomeKey, exception.Message));
        }
        return new TopologySettings(topology ?? Topology.Local, home, all, warnings);
    }
}
