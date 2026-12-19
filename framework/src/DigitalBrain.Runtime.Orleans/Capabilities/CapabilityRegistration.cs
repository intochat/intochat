using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

public static class CapabilityRegistration
{
    public static IServiceCollection AddSecretsCapability<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IServiceCollection services)
        where TPort : class, ISecretVaultPort
    {
        ArgumentNullException.ThrowIfNull(services);
        CapabilityHosting.RemoveDeniedSecretsFallbacks(services);
        _ = services.AddSingleton(new CapabilityPortDiscovery.RegisteredPortDescriptor(typeof(ISecretVaultPort), typeof(TPort)));
        services.TryAddSingleton<TPort>();
        _ = services.AddKeyedSingleton<ISecrets>(Capability.Secrets.V1Id, (sp, _) => new SecretsCapability(sp.GetRequiredService<TPort>(), sp.GetService<ILogger<SecretsCapability>>()) { Declarations = TopologyHosting.ComposedDeclarations(sp) });
        return services;
    }

    public static IServiceCollection AddSecretsCapability<TBackingPort>(this IServiceCollection services, Func<IServiceProvider, ISecretVaultPort> resolvePort)
        where TBackingPort : class, ISecretVaultPort
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(resolvePort);
        CapabilityHosting.RemoveDeniedSecretsFallbacks(services);
        _ = services.AddSingleton(new CapabilityPortDiscovery.RegisteredPortDescriptor(typeof(ISecretVaultPort), typeof(TBackingPort)));
        _ = services.AddKeyedSingleton<ISecrets>(Capability.Secrets.V1Id, (sp, _) => new SecretsCapability(resolvePort(sp), sp.GetService<ILogger<SecretsCapability>>()) { Declarations = TopologyHosting.ComposedDeclarations(sp) });
        return services;
    }

    public static IServiceCollection AddIdentityCapability<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IServiceCollection services)
        where TPort : class, IIdentityDirectoryPort
    {
        ArgumentNullException.ThrowIfNull(services);
        CapabilityHosting.RemoveDeniedIdentityFallbacks(services);
        _ = services.AddSingleton(new CapabilityPortDiscovery.RegisteredPortDescriptor(typeof(IIdentityDirectoryPort), typeof(TPort)));
        services.TryAddSingleton<TPort>();
        _ = services.AddKeyedSingleton<IIdentity>(Capability.Identity.V1Id, (sp, _) => new BoundIdentity(CapabilityHosting.WrapPort(sp.GetRequiredService<TPort>()), sp.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance));
        _ = services.AddKeyedSingleton<IGrants>(Capability.Identity.V1Id, (sp, _) => new BoundIdentity(CapabilityHosting.WrapPort(sp.GetRequiredService<TPort>()), sp.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance));
        services.TryAddSingleton<IIdentity>(sp => sp.GetRequiredKeyedService<IIdentity>(Capability.Identity.V1Id));
        services.TryAddSingleton<IGrants>(sp => sp.GetRequiredKeyedService<IGrants>(Capability.Identity.V1Id));
        return services;
    }

    public static IServiceCollection AddIdentitySessions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IServiceCollection services)
        where TPort : class, IIdentitySessionPort
    {
        ArgumentNullException.ThrowIfNull(services);
        CapabilityHosting.RemoveDeniedSessionsFallbacks(services);
        services.TryAddSingleton<TPort>();
        services.TryAddSingleton<IIdentitySessionPort>(sp => sp.GetRequiredService<TPort>());
        services.TryAddSingleton(TopologyHosting.ComposedDeclarations);
        _ = services.AddKeyedSingleton<BoundSessions>(Capability.Identity.V1Id, (sp, _) => new BoundSessions(CapabilityHosting.WrapPort(sp.GetRequiredService<TPort>()), sp.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance, sp.GetRequiredService<ModuleDeclarations>().RequirePrivileged));
        _ = services.AddKeyedSingleton<ISessions>(Capability.Identity.V1Id, (sp, key) => sp.GetRequiredKeyedService<BoundSessions>(key));
        _ = services.AddKeyedSingleton<IIdentityProvider>(Capability.Identity.V1Id, (sp, key) => sp.GetRequiredKeyedService<BoundSessions>(key));
        services.TryAddSingleton<ISessions>(sp => sp.GetRequiredKeyedService<ISessions>(Capability.Identity.V1Id));
        services.TryAddSingleton<IIdentityProvider>(sp => sp.GetRequiredKeyedService<IIdentityProvider>(Capability.Identity.V1Id));
        return services;
    }

    public static IHostApplicationBuilder AddIdentitySessions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IHostApplicationBuilder builder)
        where TPort : class, IIdentitySessionPort
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.Services.AddIdentitySessions<TPort>();
        return builder;
    }

    public static IHostApplicationBuilder AddSecretsCapability<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IHostApplicationBuilder builder)
        where TPort : class, ISecretVaultPort
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.Services.AddSecretsCapability<TPort>();
        return builder;
    }

    public static IHostApplicationBuilder AddIdentityCapability<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IHostApplicationBuilder builder)
        where TPort : class, IIdentityDirectoryPort
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.Services.AddIdentityCapability<TPort>();
        return builder;
    }
}
