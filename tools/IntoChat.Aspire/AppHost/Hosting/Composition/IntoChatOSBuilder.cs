using System.Diagnostics.CodeAnalysis;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Orleans;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public sealed partial class IntoChatOSBuilder
{
    private readonly Dictionary<string, string?> _settings = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _software = [];
    private readonly List<ISoftwareResourceProjection> _projections = [];
    private readonly List<IResource> _startupDependencies = [];
    private readonly Dictionary<Type, object> _states = [];

    internal IntoChatOSBuilder(
        IDistributedApplicationBuilder builder,
        string name,
        IResourceBuilder<IntoChatOSResource> resource,
        OrleansService orleans)
    {
        ApplicationBuilder = builder;
        Name = name;
        Resource = resource;
        Orleans = orleans;
    }

    public string Name { get; }
    public bool ShowsShortNames { get; internal init; } = true;
    public string ServiceId { get; internal init; } = null!;
    public string ClusterId { get; internal init; } = null!;
    public string GrainStateContainer { get; internal init; } = null!;
    public string? Environment { get; internal init; }
    public string? ClusteringResourceName { get; set; }
    public DeploymentProfile? Profile { get; internal set; }
    public IDistributedApplicationBuilder ApplicationBuilder { get; }
    public IResourceBuilder<IntoChatOSResource> Resource { get; }
    public IResourceBuilder<AzureBlobStorageResource>? GrainState { get; set; }
    public IResourceBuilder<AzureStorageResource>? Storage { get; set; }
    public OrleansService Orleans { get; }
    public IResourceBuilder<AzureTableStorageResource>? Clustering { get; set; }
    public IResourceBuilder<AzureTableStorageResource>? Reminders { get; set; }
    public IdentityHostOptions? Identity { get; private set; }
    internal IReadOnlyDictionary<string, string?> Settings => _settings;
    internal IReadOnlyList<ISoftwareResourceProjection> Projections => _projections;
    internal IReadOnlyList<IResource> StartupDependencies => _startupDependencies;
    internal IReadOnlyList<string> Modules => _software;

    public IntoChatOSBuilder WithHttpIdentity()
    {
        Identity = HttpIdentityProjection.FromConfiguration(ApplicationBuilder.Configuration);
        return this;
    }

    public string ResourceName(string name) => $"{Name}-{name}";

    public string ChildName(string softwareId, string child, string fallbackName)
        => ShowsShortNames ? ResourceNames.Child(softwareId, child) : fallbackName;

    public TState GetOrAddState<TState>(Func<IntoChatOSBuilder, TState> create, out bool added)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(create);
        if (_states.TryGetValue(typeof(TState), out var existing))
        {
            added = false;
            return (TState)existing;
        }

        var state = create(this);
        _states.Add(typeof(TState), state);
        added = true;
        return state;
    }

    public void AddProjection(ISoftwareResourceProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        if (_projections.Any(existing => existing.GetType() == projection.GetType()))
        {
            throw new InvalidOperationException($"{projection.GetType().Name} is already configured on brain '{Name}'. Add it exactly once.");
        }

        _projections.Add(projection);
    }

    public void RequireHealthyBeforeStart(IResource dependency)
    {
        ArgumentNullException.ThrowIfNull(dependency);
        if (!_startupDependencies.Contains(dependency))
        {
            _startupDependencies.Add(dependency);
        }
    }

    internal void RegisterSoftware(string softwareId)
    {
        if (!_software.Contains(softwareId, StringComparer.OrdinalIgnoreCase))
        {
            _software.Add(softwareId);
        }
    }

    internal void SetDefaultSetting(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (string.IsNullOrWhiteSpace(ApplicationBuilder.Configuration[key]) && !_settings.ContainsKey(key))
        {
            _settings[key] = value;
        }
    }

    internal void SetSetting(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _settings[key] = value;
    }

    internal bool TryGetState<TState>([NotNullWhen(true)] out TState? state) where TState : class
    {
        if (_states.TryGetValue(typeof(TState), out var existing))
        {
            state = (TState)existing;
            return true;
        }

        state = null;
        return false;
    }

    internal bool HasResource(string name)
        => ApplicationBuilder.Resources.Any(resource => string.Equals(resource.Name, name, StringComparison.OrdinalIgnoreCase));
}
