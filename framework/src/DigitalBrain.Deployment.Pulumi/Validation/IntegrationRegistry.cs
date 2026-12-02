namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Declarative registry of <see cref="IntegrationRequirement"/> entries used by preflight validation
/// and container secret binding.
/// </summary>
public sealed class IntegrationRegistry
{
    private readonly Dictionary<string, IntegrationRequirement> _requirements = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes an empty <see cref="IntegrationRegistry"/>.
    /// </summary>
    public IntegrationRegistry()
    {
    }

    /// <summary>
    /// Initializes an <see cref="IntegrationRegistry"/> populated with the given requirements.
    /// </summary>
    public IntegrationRegistry(IEnumerable<IntegrationRequirement> requirements)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        foreach (var requirement in requirements)
        {
            Register(requirement);
        }
    }

    /// <summary>
    /// Gets all registered <see cref="IntegrationRequirement"/> entries.
    /// </summary>
    public IReadOnlyCollection<IntegrationRequirement> Requirements => _requirements.Values;

    /// <summary>
    /// Registers or replaces an <see cref="IntegrationRequirement"/> by its <see cref="IntegrationRequirement.IntegrationId"/>.
    /// </summary>
    public IntegrationRegistry Register(IntegrationRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        ArgumentException.ThrowIfNullOrWhiteSpace(requirement.IntegrationId);

        _requirements[requirement.IntegrationId.Trim()] = requirement;
        return this;
    }

    /// <summary>
    /// Attempts to resolve a registered requirement by integration ID.
    /// </summary>
    public bool TryGet(string integrationId, out IntegrationRequirement? requirement)
    {
        if (string.IsNullOrWhiteSpace(integrationId))
        {
            requirement = null;
            return false;
        }

        return _requirements.TryGetValue(integrationId.Trim(), out requirement);
    }

    /// <summary>
    /// Resolves requirements for the specified enabled integration IDs.
    /// Throws <see cref="KeyNotFoundException"/> if any enabled ID is unknown when
    /// <paramref name="ignoreUnknown"/> is <see langword="false"/>.
    /// </summary>
    public IReadOnlyList<IntegrationRequirement> ResolveEnabled(
        IEnumerable<string> enabledIntegrationIds,
        bool ignoreUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(enabledIntegrationIds);

        var resolved = new List<IntegrationRequirement>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawId in enabledIntegrationIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            var id = rawId.Trim();
            if (!seen.Add(id))
            {
                continue;
            }

            if (_requirements.TryGetValue(id, out var requirement))
            {
                resolved.Add(requirement);
            }
            else if (!ignoreUnknown)
            {
                throw new KeyNotFoundException($"Integration '{id}' is not registered in IntegrationRegistry.");
            }
        }

        return resolved;
    }
}
