namespace DigitalBrain.Deployment.Pulumi;

public sealed class IntegrationRegistry
{
    private readonly Dictionary<string, IntegrationRequirement> _requirements = new(StringComparer.OrdinalIgnoreCase);

    public IntegrationRegistry() { }

    public IntegrationRegistry(IEnumerable<IntegrationRequirement> requirements)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        foreach (var requirement in requirements) { Register(requirement); }
    }

    public IReadOnlyCollection<IntegrationRequirement> Requirements => _requirements.Values;

    public IntegrationRegistry Register(IntegrationRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        ArgumentException.ThrowIfNullOrWhiteSpace(requirement.IntegrationId);
        _requirements[requirement.IntegrationId.Trim()] = requirement;
        return this;
    }

    public bool TryGet(string integrationId, out IntegrationRequirement? requirement)
    {
        if (string.IsNullOrWhiteSpace(integrationId))
        {
            requirement = null;
            return false;
        }
        return _requirements.TryGetValue(integrationId.Trim(), out requirement);
    }

    public IReadOnlyList<IntegrationRequirement> ResolveEnabled(IEnumerable<string> enabledIntegrationIds, bool ignoreUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(enabledIntegrationIds);
        var resolved = new List<IntegrationRequirement>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in enabledIntegrationIds)
        {
            if (string.IsNullOrWhiteSpace(rawId)) { continue; }
            var id = rawId.Trim();
            if (!seen.Add(id)) { continue; }
            if (_requirements.TryGetValue(id, out var requirement)) { resolved.Add(requirement); }
            else if (!ignoreUnknown) { throw new KeyNotFoundException($"Integration '{id}' is not registered in IntegrationRegistry."); }
        }
        return resolved;
    }
}
