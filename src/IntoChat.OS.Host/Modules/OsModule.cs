using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Options;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Modules;

// The host's view of one composed module: a Framework module instance, or a [Module] DigitalBrain module.
// Callers read id, contracts and topology from here. The module class itself is not a service locator.
public sealed class OsModule
{
    static OsModule() => InitializeConfigurationRoot();

#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    public static void InitializeConfigurationRoot() => DigitalBrain.Modules.Configuration.ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };
    private OsModule([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)] Type type, ModuleId id, bool requiresContainer, int order, string? licenseProduct,
        Assembly? contracts, Type? neurons, IReadOnlyList<DigitalBrain.Runtime.Orleans.ITopologyProfile> topologyProfiles,
        IReadOnlyList<IntegrationSchema>? integrationSchemas = null)
    {
        Type = type;
        Id = id;
        RequiresContainer = requiresContainer;
        Order = order;
        LicenseProduct = licenseProduct;
        Contracts = contracts;
        Neurons = neurons;
        TopologyProfiles = topologyProfiles;
        IntegrationSchemas = integrationSchemas ?? [];
    }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)]
    public Type Type { get; }
    public ModuleId Id { get; }
    public bool RequiresContainer { get; }
    public int Order { get; }
    public string? LicenseProduct { get; }
    public Assembly? Contracts { get; }
    public Type? Neurons { get; }
    public IReadOnlyList<DigitalBrain.Runtime.Orleans.ITopologyProfile> TopologyProfiles { get; }
    public IReadOnlyList<IntegrationSchema> IntegrationSchemas { get; init; } = [];
    private object? _runtime;

    // ConfigureServices and the HTTP surface share one instance. A DigitalBrain module has no host-held instance until first use.
    private object Runtime() => _runtime ??= Activator.CreateInstance(Type)!;

    [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "OsModule itself has no dynamic module members requiring trimmer preservation.")]
    public static OsModule WithContracts(string id, Assembly contracts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(contracts);
        return new OsModule(typeof(OsModule), new ModuleId(id), false, 0, null, contracts, null, []);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "Module types passed to FromDigital are statically known [Module] types with public members preserved.")]
    public static OsModule FromDigital([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)] Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var manifest = ModuleManifest.Of(type);
        var id = new ModuleId(manifest.Id ?? throw new InvalidOperationException($"{type.FullName} has no module id."));
        var typed = typeof(IOsModule).IsAssignableFrom(type) ? (IOsModule)Activator.CreateInstance(type)! : null;
        var requiresContainer = (typed?.RequiresContainer ?? Flag(type, "RequiresContainer"))
            || manifest.Needs.Any(need => need.Kind == NeedKind.Sandbox && need.Image is not null);
        return new OsModule(
            type,
            id,
            requiresContainer,
            typed?.Order ?? Number(type, "Order"),
            typed?.LicenseProduct ?? Text(type, "LicenseProduct"),
            typed?.Contracts ?? ContractsOf(type),
            typed?.Neurons ?? NeuronsOf(type),
            typed is not null ? typed.TopologyProfiles : Profiles(type),
            ReadSchemas(type))
        {
            _runtime = typed,
        };
    }

    public static IReadOnlyList<IntegrationSchema> ReadSchemas([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)] Type module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return [.. Declared(module, "Integration"), .. Declared(module, "Integrations")];
    }

    // Absent LoadsUnder means the module loads under every topology. A cloud module returns false for local.
    public bool LoadsUnder(string? topology)
    {
        if (_runtime is IOsModule typed) { return typed.LoadsUnder(topology); }
        var method = Type.GetMethod("LoadsUnder", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy, [typeof(string)]);
        if (method is null || method.ReturnType != typeof(bool)) { return true; }
        return (bool)method.Invoke(null, [topology])!;
    }

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (_runtime is IOsModule typed)
        {
            typed.ConfigureServices(services, configuration);
            return;
        }
        if (Type.GetCustomAttribute<ModuleAttribute>() is null) { return; }
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        var two = Type.GetMethod("ConfigureServices", Flags, [typeof(IServiceCollection), typeof(IConfiguration)]);
        if (two is not null)
        {
            two.Invoke(two.IsStatic ? null : Runtime(), [services, configuration]);
            return;
        }
        var one = Type.GetMethod("ConfigureServices", Flags, [typeof(IServiceCollection)]);
        if (one is null) { return; }
        one.Invoke(one.IsStatic ? null : Runtime(), [services]);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "EnableConfigurationBindingGenerator intercepts BindConfiguration at compile time; module options records and properties are preserved on ModuleManifest.Setting.")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "ModuleManifest.Setting.OptionsType carries DynamicallyAccessedMembers for all registered module options.")]
    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "ModuleManifest.Setting.OptionsType is registered via Setting.Of<TOptions>() at compile time.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Module options validation and binding run over compile-time Setting.Of<TOptions>() types.")]
    public void BindOptions(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (Type.GetCustomAttribute<ModuleAttribute>() is null) { return; }
        foreach (var setting in ModuleManifest.Of(Type).Settings)
        {
            var optionsType = setting.OptionsType;
            var section = setting.Section;
            var moduleId = Id.Value;
            services.AddOptions<Microsoft.Extensions.Options.ValidateOptionsResult>();
            typeof(OsModule).GetMethod(nameof(Bind), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(optionsType).Invoke(null, [services, section, moduleId]);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "OptionsType is preserved via Setting.Of<TOptions>().")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "OptionsType is preserved via Setting.Of<TOptions>().")]
    private static void Bind<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TOptions>(IServiceCollection services, string section, string moduleId) where TOptions : class
    {
        Action<IConfiguration, object?> bind = Microsoft.Extensions.Configuration.ConfigurationBinder.Bind;
        var builder = services.AddOptions<TOptions>().Configure<IConfiguration>((options, config) => bind(config.GetSection(section), options));
        if (!typeof(IModuleOptions).IsAssignableFrom(typeof(TOptions))) { return; }
        builder.Validate(options =>
        {
            ValidateOptions(options, moduleId);
            return true;
        }).ValidateOnStart();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Value-type setting default check allocates zero-initialized struct without invoking constructors.")]
    private static void ValidateOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TOptions>(TOptions options, string moduleId) where TOptions : class
    {
        List<DigitalBrain.Modules.Validation.ValidationIssue> issues = [];
        foreach (var property in typeof(TOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetCustomAttribute<SettingAttribute>() is not { Required: true }) { continue; }
            var value = property.GetValue(options);
            var missing = value is null
                || value is string text && string.IsNullOrWhiteSpace(text)
                || property.PropertyType.IsValueType && value.Equals(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(property.PropertyType));
            if (missing)
            {
                issues.Add(new($"{ModuleOptionsSerialization.OptionsKey(moduleId)}:{property.Name}", "required", "A value is required."));
            }
        }
        if (issues.Count != 0) { throw new DigitalBrain.Modules.Validation.ModuleValidationException([.. issues]); }
        try { ((IModuleOptions)options).Validate(); }
        catch (DigitalBrain.Modules.Validation.ModuleValidationException failure)
        {
            var prefix = ModuleOptionsSerialization.OptionsKey(moduleId);
            throw new DigitalBrain.Modules.Validation.ModuleValidationException([.. failure.Issues.Select(issue => issue with
            {
                Path = issue.Path.Length == 0 ? prefix
                    : issue.Path.Equals(prefix, StringComparison.Ordinal) || issue.Path.StartsWith(prefix + ":", StringComparison.Ordinal)
                        ? issue.Path : prefix + ":" + issue.Path,
            })]);
        }
    }

    public void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (Type.GetCustomAttribute<ModuleAttribute>() is null || !typeof(IHttpModule).IsAssignableFrom(Type)) { return; }
        var instance = Runtime();
        services.AddSingleton(Type, instance);
        services.AddSingleton(typeof(IHttpModule), instance);
    }

    // Neuron modules the catalog does not already represent (authority, confirmations, a test WithNeuronModule).
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "NeuronModules come from compile-time module types.")]
    public static void HostIndependents(IServiceCollection services, IConfiguration configuration, IEnumerable<Type> neuronModules, IEnumerable<OsModule> selected)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(neuronModules);
        ArgumentNullException.ThrowIfNull(selected);
        var owned = selected.Select(module => module.Type).Concat(selected.Select(module => module.Neurons).OfType<Type>()).ToHashSet();
        foreach (var type in neuronModules.Distinct())
        {
            if (!owned.Add(type) || !typeof(DigitalBrain.Modules.Module).IsAssignableFrom(type)) { continue; }
            if (type.GetCustomAttribute<ModuleAttribute>() is null) { continue; }
            var hosted = FromDigital(type);
            hosted.BindOptions(services);
            hosted.ConfigureServices(services, configuration);
            hosted.Register(services);
        }
    }

    private static bool Flag([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type, string name)
        => type.GetProperty(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) is true;

    private static int Number([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type, string name)
        => type.GetProperty(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) is int value ? value : 0;

    private static string? Text([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type, string name)
        => type.GetProperty(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as string;

    private static Assembly? ContractsOf([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
        => type.GetProperty("Contracts", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as Assembly;

    // A module may name a different [Module] type whose assembly holds its neurons. Absent means this type.
    private static Type NeuronsOf([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
        => type.GetProperty("Neurons", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as Type ?? type;

    private static IReadOnlyList<DigitalBrain.Runtime.Orleans.ITopologyProfile> Profiles([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
        => type.GetProperty("TopologyProfiles", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null)
            as IReadOnlyList<DigitalBrain.Runtime.Orleans.ITopologyProfile> ?? [];

    private static IEnumerable<IntegrationSchema> Declared([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)] Type module, string member)
    {
        const BindingFlags Static = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var value = module.GetProperty(member, Static)?.GetValue(null) ?? module.GetField(member, Static)?.GetValue(null);
        return value switch
        {
            IntegrationSchema single => [single],
            IEnumerable<IntegrationSchema> many => many,
            _ => [],
        };
    }
}
