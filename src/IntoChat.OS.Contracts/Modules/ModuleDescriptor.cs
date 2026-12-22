using System.Reflection;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Limits;
using IntoChat.OS.Modules.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules;

public sealed record ScreenDescriptor(
    Type ScreenType,
    string NeuronType,
    string AppName,
    string Title,
    string Description = "",
    string? Icon = null,
    string? Category = null,
    int? Dock = null,
    int LaunchMode = 0,
    bool IsStudio = false,
    Func<object?>? BundleAccessor = null);

public sealed record ModuleAuth(string Scheme, IReadOnlyList<string> Scopes);

public sealed record ModuleDescriptor(
    ModuleId Id,
    Type ModuleType,
    IReadOnlyList<Type> NeuronTypes,
    IReadOnlyList<ScreenDescriptor> Screens,
    IReadOnlyList<Type> SignalTypes)
{
    public IReadOnlyList<CapabilityId> Provides { get; init; } = [];
    public IReadOnlyList<CapabilityId> Requires { get; init; } = [];
    public IReadOnlyList<Need> Needs { get; init; } = [];
    public IReadOnlyList<Setting> Settings { get; init; } = [];
    public IReadOnlyList<Secret> Secrets { get; init; } = [];
    public IReadOnlyList<PrivilegedGrant> Privileged { get; init; } = [];
    public ModuleAuth? Auth { get; init; }
    public IReadOnlyList<ActionDescriptor> Actions { get; init; } = [];
    public IReadOnlyList<IntegrationSchema> Integrations { get; init; } = [];
    public IReadOnlyList<ConnectorDefinition> Connectors { get; init; } = [];
    public IReadOnlyList<string> SubModuleIds { get; init; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<Secret>> ScopedSecrets { get; init; } = new Dictionary<string, IReadOnlyList<Secret>>(StringComparer.Ordinal);
    public Assembly? ContractsAssembly { get; init; }
    public bool RequiresContainer { get; init; }
    public int Order { get; init; }
    public string? LicenseProduct { get; init; }
    public Func<string?, bool>? LoadsUnder { get; init; }
    public Action<IServiceCollection, IConfiguration>? ConfigureServicesAction { get; init; }

    public bool SupportsTopology(string? topology) => LoadsUnder is null || LoadsUnder(topology);

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ConfigureServicesAction?.Invoke(services, configuration);
    }

    public bool OwnsId(string id)
        => string.Equals(Id.Value, id, StringComparison.OrdinalIgnoreCase)
            || SubModuleIds.Any(sub => string.Equals(sub, id, StringComparison.OrdinalIgnoreCase));
}
