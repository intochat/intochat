using System.Diagnostics.CodeAnalysis;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Orleans;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public sealed partial class IntoChatOSBuilder
{
    private readonly Dictionary<string, IConfiguration> _compiledConfiguration = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _settings = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _modules = [];
    private readonly List<IntoChatOSModuleProjection> _projections = [];
    private readonly List<IResource> _startupDependencies = [];
    private readonly Dictionary<Type, object> _states = [];
    private readonly Dictionary<string, IResourceBuilder<IntoChatOSModuleResource>> _moduleNodes = new(StringComparer.Ordinal);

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
    internal IReadOnlyList<IntoChatOSModuleProjection> Projections => _projections;
    internal IReadOnlyList<IResource> StartupDependencies => _startupDependencies;
    internal IReadOnlyList<string> Modules => _modules;

    public IConfiguration GetModuleConfiguration(string id)
        => _compiledConfiguration.TryGetValue(id, out var configuration) ? configuration : ApplicationBuilder.Configuration;

    public IntoChatOSBuilder WithHttpIdentity()
    {
        Identity = HttpIdentityProjection.FromConfiguration(ApplicationBuilder.Configuration);
        return this;
    }

    public string ResourceName(string name) => $"{Name}-{name}";

    public string ChildName(string moduleId, string child, string legacyName)
        => ResourceNames.ChildFor(ApplicationBuilder, moduleId, child, legacyName);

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

    public void AddProjection(IntoChatOSModuleProjection projection)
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

    public IResourceBuilder<IntoChatOSModuleResource> GetOrAddModuleNode(string moduleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        if (_moduleNodes.TryGetValue(moduleId, out var existing))
        {
            return existing;
        }

        var nodeName = ShowsShortNames ? ResourceNames.NodeFor(ApplicationBuilder, moduleId, ResourceName(moduleId)) : ResourceName(moduleId);
        var node = ApplicationBuilder.AddResource(new IntoChatOSModuleResource(nodeName))
            .ExcludeFromManifest()
            .WithIconName(ResourceNames.Icon(moduleId));
        node.WithParentRelationship(Resource);
        node.WithInitialState(new CustomResourceSnapshot
        {
            ResourceType = "Component",
            CreationTimeStamp = DateTime.UtcNow,
            State = KnownResourceStates.Running,
            Properties = [new(CustomResourceKnownProperties.Source, moduleId)],
        });
        _moduleNodes.Add(moduleId, node);
        return node;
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
