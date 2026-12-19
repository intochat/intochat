using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans;

public static class TopologyHosting
{
    public const string CloudPackage = "DigitalBrain.Runtime.Orleans.Azure";

    private static ITopologyProfile[] BuiltIn(RuntimeOptions options) => [new LocalProfile(options), new LocalCloudProfile(options), new BareMetalProfile(options)];

    public static ITopologyProfile UseTopology(
        this IHostApplicationBuilder builder,
        IReadOnlyList<ModuleManifest> modules,
        IReadOnlyList<RetiredSetting> retired,
        params ITopologyProfile[] additional)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(retired);
        ArgumentNullException.ThrowIfNull(additional);
        var options = ValidateOptionsAndAdditional(builder, additional);
        PrependHomeSettingsSource(builder.Configuration, options);
        var settings = TopologySettings.Parse(builder.Configuration, retired, options);
        var (selected, issues) = ResolveAndValidateProfile(builder, modules, settings, options, additional);
        TopologyValidator.ThrowIfInvalid(issues);
        return ApplySelectedProfile(builder, selected!, settings, modules);
    }

    private static RuntimeOptions ValidateOptionsAndAdditional(IHostApplicationBuilder builder, ITopologyProfile[] additional)
    {
        var options = RuntimeOptions.From(builder.Services);
        builder.Services.TryAddSingleton(options);
        foreach (var holder in additional.OfType<IRuntimeOptionsHolder>())
        {
            if (holder.Options != options)
            {
                throw new InvalidOperationException(
                    $"{holder.GetType().Name} was built with RuntimeOptions keyed {holder.Options.TopologyKey} (home {holder.Options.DefaultHomeDirectoryName}), "
                    + $"but the host registered RuntimeOptions keyed {options.TopologyKey} (home {options.DefaultHomeDirectoryName}); build the topology with the host's options.");
            }
        }
        return options;
    }

    private static void PrependHomeSettingsSource(IConfigurationManager configuration, RuntimeOptions options)
    {
        if (TryResolveHome(configuration, options) is not { } home) { return; }
        var json = new JsonConfigurationSource { Path = home.SettingsFile, Optional = true, ReloadOnChange = false };
        json.ResolveFileProvider();
        configuration.Sources.Insert(0, json);
    }

    private static (ITopologyProfile? Selected, List<TopologyIssue> Issues) ResolveAndValidateProfile(
        IHostApplicationBuilder builder, IReadOnlyList<ModuleManifest> modules, TopologySettings settings, RuntimeOptions options, ITopologyProfile[] additional)
    {
        var issues = settings.Issues.ToList();
        ITopologyProfile? selected = null;
        if (!settings.Issues.Any(issue => issue.Key == options.TopologyKey))
        {
            selected = additional.Concat(BuiltIn(options)).FirstOrDefault(candidate => candidate.Topology == settings.Topology);
            if (selected is null)
            {
                issues.Add(new TopologyIssue(options.TopologyKey, settings.Topology == Topology.Cloud
                    ? $"Topology=cloud requires {CloudPackage}; reference it and pass its implementation."
                    : $"Topology={settings.Topology.ToConfigValue()} has no registered implementation."));
            }
        }
        if (selected is not null)
        {
            builder.Configuration.Sources.Insert(0, new MemoryConfigurationSource { InitialData = selected.Defaults });
            issues.AddRange(selected.Validate(builder.Configuration, modules));
            issues.AddRange(TopologyValidator.ValidateNeeds(selected.Topology, selected.Bindings, modules, ClusterStoreHosting.HasClusterStore(builder.Services), options));
        }
        return (selected, issues);
    }

    private static ITopologyProfile ApplySelectedProfile(
        IHostApplicationBuilder builder, ITopologyProfile selected, TopologySettings settings, IReadOnlyList<ModuleManifest> modules)
    {
        var context = TopologyContext.Create(settings.Topology, settings.Home!, builder.Configuration, modules);
        selected.ConfigureConfiguration(builder.Configuration, context);
        selected.ConfigureServices(builder.Services, context);
        _ = builder.Services.AddSingleton(selected);
        _ = builder.Services.AddSingleton(context);
        _ = builder.Services.AddSingleton(settings);
        _ = builder.Services.AddHostedService<TopologyWarningLog>();
        return selected;
    }

    public static ITopologyProfile UseModuleTopology(
        this IHostApplicationBuilder builder,
        IReadOnlyList<Type> modules,
        IReadOnlyList<RetiredSetting> retired,
        params ITopologyProfile[] additional)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(modules);
        var moduleTypes = modules.Where(static t => typeof(Module).IsAssignableFrom(t)).ToArray();
        var selected = builder.UseTopology([.. moduleTypes.Select(ModuleManifest.Of)], retired, additional);
        _ = builder.Services.AddSingleton(new ModuleAssemblies([.. modules.Select(module => module.Assembly).Distinct()], moduleTypes));
        return selected;
    }

    public static IReadOnlyList<TopologyIssue> ValidateNeeds(ITopologyProfile topology, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(topology);
        return TopologyValidator.ValidateNeeds(topology.Topology, topology.Bindings, modules);
    }

    public static IReadOnlyList<TopologyIssue> ValidateNeeds(ITopologyProfile topology, IReadOnlyList<ModuleManifest> modules, bool clusterStoreRegistered)
    {
        ArgumentNullException.ThrowIfNull(topology);
        return TopologyValidator.ValidateNeeds(topology.Topology, topology.Bindings, modules, clusterStoreRegistered);
    }

    public static IHostApplicationBuilder UseRuntimeOptions(this IHostApplicationBuilder builder, RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        _ = builder.Services.RemoveAll<RuntimeOptions>();
        _ = builder.Services.AddSingleton(options);
        return builder;
    }

    public static ISiloBuilder ConfigureTopologySilo(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var selected = Instance<ITopologyProfile>(silo.Services);
        var context = Instance<TopologyContext>(silo.Services);
        selected.ConfigureSilo(silo, context);
        var moduleTypes = silo.Services.Select(d => d.ImplementationInstance).OfType<ModuleAssemblies>().SelectMany(m => m.Modules).Distinct().ToList();
        Capabilities.ModuleCapabilityValidator.Validate(Capabilities.CapabilityHosting.Registry(silo.Services), moduleTypes);
        _ = silo.AddDigitalBrainRuntime([.. silo.Services.Select(d => d.ImplementationInstance).OfType<ModuleAssemblies>().SelectMany(m => m.Assemblies).Append(typeof(Signal).Assembly).Distinct()]);
        foreach (var registration in ClusterStoreHosting.Registrations(silo.Services)) { registration.Register(silo); }
        _ = silo.AddPlacementDirector<Placement.BrainAffinePlacement, Placement.BrainAffinePlacementDirector>();
        return silo;
    }

    private static T Instance<T>(IServiceCollection services)
        => services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(T) && !descriptor.IsKeyedService)?.ImplementationInstance is T value
            ? value
            : throw new InvalidOperationException($"Call {nameof(UseTopology)} on the host builder before configuring the silo.");

    internal static ModuleDeclarations ComposedDeclarations(IServiceProvider services)
        => new([.. ComposedModules(services).Select(ModuleManifest.Of)]);

    internal static Type[] ComposedModules(IServiceProvider services)
        => [.. services.GetServices<ModuleAssemblies>().SelectMany(assemblies => assemblies.Modules).Distinct()];

    private sealed record ModuleAssemblies(System.Reflection.Assembly[] Assemblies, Type[] Modules);

    private static StateHome? TryResolveHome(IConfiguration configuration, RuntimeOptions options)
    {
        try { return StateHome.Resolve(configuration, options); }
        catch (InvalidOperationException) { return null; }
    }
}
