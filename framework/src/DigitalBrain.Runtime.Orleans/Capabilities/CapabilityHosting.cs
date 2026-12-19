using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Orleans.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

public static class CapabilityHosting
{
    internal static IIdentityDirectoryPort WrapPort(IIdentityDirectoryPort port)
        => port is PlatformIdentityDirectoryPort ? port : new PlatformIdentityDirectoryPort(port);

    internal static IIdentitySessionPort WrapPort(IIdentitySessionPort port)
        => port is PlatformIdentitySessionPort ? port : new PlatformIdentitySessionPort(port);

    private static ICallerAmbient Callers(IServiceProvider services)
        => services.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance;

    internal static readonly Func<IServiceProvider, object?, IIdentity> DeniedIdentityFactory =
        static (sp, _) => new BoundIdentity(WrapPort(sp.GetService<IIdentityDirectoryPort>() ?? DeniedIdentityDirectoryPort.Instance), Callers(sp));

    internal static readonly Func<IServiceProvider, object?, IGrants> DeniedGrantsFactory =
        static (sp, _) => new BoundIdentity(WrapPort(sp.GetService<IIdentityDirectoryPort>() ?? DeniedIdentityDirectoryPort.Instance), Callers(sp));

    internal static readonly Func<IServiceProvider, object?, ISecrets> DeniedSecretsFactory =
        static (sp, _) => new SecretsCapability(
            sp.GetService<ISecretVaultPort>() ?? DeniedSecretVaultPort.Instance,
            sp.GetService<ILogger<SecretsCapability>>(),
            Callers(sp))
        {
            Declarations = TopologyHosting.ComposedDeclarations(sp),
        };

    internal static readonly Func<IServiceProvider, object?, BoundSessions> DeniedSessionsCapabilityFactory =
        static (sp, _) => new BoundSessions(
            WrapPort(sp.GetService<IIdentitySessionPort>() ?? DeniedIdentitySessionPort.Instance),
            Callers(sp),
            TopologyHosting.ComposedDeclarations(sp).RequirePrivileged);

    internal static readonly Func<IServiceProvider, object?, ISessions> DeniedSessionsFactory =
        static (sp, key) => sp.GetRequiredKeyedService<BoundSessions>(key);

    internal static readonly Func<IServiceProvider, object?, IIdentityProvider> DeniedIdentityDescriptorFactory =
        static (sp, key) => sp.GetRequiredKeyedService<BoundSessions>(key);

    public static IHostApplicationBuilder ConfigureCapabilities(this IHostApplicationBuilder builder, Action<CapabilityRegistry> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        configure(Registry(builder.Services));
        return builder;
    }

    internal static CapabilityRegistry Registry(IServiceCollection services)
    {
        if (services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(CapabilityRegistry) && !descriptor.IsKeyedService)?.ImplementationInstance
            is CapabilityRegistry existing)
        {
            return existing;
        }

        var registry = new CapabilityRegistry();
        services.AddSingleton(registry);
        return registry;
    }

    internal static bool IsDeniedIdentityFallback(ServiceDescriptor descriptor)
        => MatchesKeyedFactory(descriptor, DeniedIdentityFactory, DeniedGrantsFactory, DeniedSecretsFactory,
            DeniedSessionsCapabilityFactory, DeniedSessionsFactory, DeniedIdentityDescriptorFactory);

    internal static void RemoveDeniedIdentityFallbacks(IServiceCollection services)
        => RemoveKeyedFactories(services, DeniedIdentityFactory, DeniedGrantsFactory);

    internal static void RemoveDeniedSecretsFallbacks(IServiceCollection services)
        => RemoveKeyedFactories(services, DeniedSecretsFactory);

    internal static void RemoveDeniedSessionsFallbacks(IServiceCollection services)
        => RemoveKeyedFactories(services, DeniedSessionsCapabilityFactory, DeniedSessionsFactory, DeniedIdentityDescriptorFactory);

    private static void RemoveKeyedFactories(IServiceCollection services, params ReadOnlySpan<Delegate> factories)
    {
        for (var index = services.Count - 1; index >= 0; index--)
        {
            if (MatchesKeyedFactory(services[index], factories)) { services.RemoveAt(index); }
        }
    }

    private static bool MatchesKeyedFactory(ServiceDescriptor descriptor, params ReadOnlySpan<Delegate> factories)
    {
        if (!descriptor.IsKeyedService || descriptor.KeyedImplementationFactory is not { } candidate) { return false; }
        foreach (var factory in factories)
        {
            if (ReferenceEquals(candidate, factory)) { return true; }
        }
        return false;
    }

    internal static void CapturePortDescriptors(IServiceCollection services)
        => CapabilityPortDiscovery.CapturePortDescriptors(services);

    internal static System.Collections.Generic.IEnumerable<System.Reflection.Assembly> RegisteredPortAssemblies(IServiceProvider services)
        => CapabilityPortDiscovery.RegisteredPortAssemblies(services);

    internal static System.Collections.Generic.IEnumerable<Type> RegisteredPortModules(IServiceProvider services)
        => CapabilityPortDiscovery.RegisteredPortModules(services);

    internal static void AddCapabilityBroker(this IServiceCollection services)
    {
        CapturePortDescriptors(services);
        var registry = Registry(services);
        services.TryAddSingleton<Storage.StorageAccessLog>();
        AddKeyedFallback(services, typeof(IIdentity), Capability.Identity.V1Id, DeniedIdentityFactory);
        AddKeyedFallback(services, typeof(IGrants), Capability.Identity.V1Id, DeniedGrantsFactory);
        AddKeyedFallback(services, typeof(ISecrets), Capability.Secrets.V1Id, DeniedSecretsFactory);
        AddSessionFallbacks(services);
        services.TryAddSingleton<IIdentity>(sp => sp.GetRequiredKeyedService<IIdentity>(Capability.Identity.V1Id));
        services.TryAddSingleton<IGrants>(sp => sp.GetRequiredKeyedService<IGrants>(Capability.Identity.V1Id));
        services.TryAddSingleton<ISecrets>(sp => sp.GetRequiredKeyedService<ISecrets>(Capability.Secrets.V1Id));
        services.TryAddSingleton(sp => new CapabilityBroker(
            registry, sp.GetService<ICapabilityConnections>() ?? DeniedCapabilityConnections.Instance,
            sp, sp.GetServices<ICapabilityBindingInterceptor>()));
        services.TryAddSingleton<ICapabilityBroker>(sp => sp.GetRequiredService<CapabilityBroker>());
        _ = services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>>(new SingleCapabilityCheck(registry, services));
    }

    private static void AddSessionFallbacks(IServiceCollection services)
    {
        var hasSessionPort = services.Any(descriptor => !descriptor.IsKeyedService && descriptor.ServiceType == typeof(IIdentitySessionPort))
            || services.Any(descriptor => descriptor.IsKeyedService && descriptor.ServiceType == typeof(ISessions) && Capability.Identity.V1Id.Equals(descriptor.ServiceKey as string, StringComparison.Ordinal));
        if (!hasSessionPort) { return; }

        AddKeyedFallback(services, typeof(BoundSessions), Capability.Identity.V1Id, DeniedSessionsCapabilityFactory);
        AddKeyedFallback(services, typeof(ISessions), Capability.Identity.V1Id, DeniedSessionsFactory);
        AddKeyedFallback(services, typeof(IIdentityProvider), Capability.Identity.V1Id, DeniedIdentityDescriptorFactory);
        services.TryAddSingleton<ISessions>(sp => sp.GetRequiredKeyedService<ISessions>(Capability.Identity.V1Id));
        services.TryAddSingleton<IIdentityProvider>(sp => sp.GetRequiredKeyedService<IIdentityProvider>(Capability.Identity.V1Id));
    }

    private static void AddKeyedFallback(IServiceCollection services, Type serviceType, string key, Func<IServiceProvider, object?, object> factory)
    {
        if (!services.Any(d => d.IsKeyedService && d.ServiceType == serviceType && key.Equals(d.ServiceKey as string, StringComparison.Ordinal)))
        {
            _ = services.AddKeyedSingleton(serviceType, key, factory);
        }
    }

    private sealed class SingleCapabilityCheck(CapabilityRegistry registry, IServiceCollection services) : ILifecycleParticipant<ISiloLifecycle>
    {
        public void Participate(ISiloLifecycle lifecycle)
            => _ = lifecycle.Subscribe(nameof(SingleCapabilityCheck), ServiceLifecycleStage.First, _ =>
            {
                var issues = CapabilityBroker.SingleRegistrationIssues(registry, services);
                return issues.Count == 0 ? Task.CompletedTask : throw new InvalidOperationException(string.Join(Environment.NewLine, issues));
            });
    }
}
