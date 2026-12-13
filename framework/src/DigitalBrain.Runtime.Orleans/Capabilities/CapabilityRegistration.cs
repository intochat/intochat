using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

/// <summary>
/// Registers the runtime's single-connection capabilities over a host port (R4-02, D-09): keyed singletons under the capability
/// id, which <see cref="ICapabilityBroker.Resolve{TCapability}"/> reads. Registering a capability twice fails silo startup
/// (the single-registration check of <see cref="CapabilityHosting"/>).
/// </summary>
public static class CapabilityRegistration
{
    /// <summary>
    /// secrets@1 (<see cref="SecretsCapability"/>) over <typeparamref name="TPort"/>; named secrets are checked against the
    /// manifests of the modules the host composed.
    /// </summary>
    public static IServiceCollection AddSecretsCapability<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IServiceCollection services) where TPort : class, ISecretVaultPort
    {
        ArgumentNullException.ThrowIfNull(services);
        CapabilityHosting.RemoveDeniedSecretsFallbacks(services);
        services.AddSingleton(new CapabilityHosting.RegisteredPortDescriptor(typeof(ISecretVaultPort), typeof(TPort)));
        services.TryAddSingleton<TPort>();
        services.AddKeyedSingleton<ISecrets>(Capability.Secrets.V1Id, (sp, _) => new SecretsCapability(sp.GetRequiredService<TPort>(), sp.GetService<ILogger<SecretsCapability>>()) { Declarations = TopologyHosting.ComposedDeclarations(sp) });
        return services;
    }

    /// <summary>
    /// secrets@1 (<see cref="SecretsCapability"/>) over a host-registered <see cref="ISecretVaultPort"/> backed by
    /// <typeparamref name="TBackingPort"/> (used for automatic module discovery in <see cref="CapabilityHosting"/>).
    /// </summary>
    public static IServiceCollection AddSecretsCapability<TBackingPort>(this IServiceCollection services, Func<IServiceProvider, ISecretVaultPort> resolvePort) where TBackingPort : class, ISecretVaultPort
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(resolvePort);
        CapabilityHosting.RemoveDeniedSecretsFallbacks(services);
        services.AddSingleton(new CapabilityHosting.RegisteredPortDescriptor(typeof(ISecretVaultPort), typeof(TBackingPort)));
        services.AddKeyedSingleton<ISecrets>(Capability.Secrets.V1Id, (sp, _) => new SecretsCapability(resolvePort(sp), sp.GetService<ILogger<SecretsCapability>>()) { Declarations = TopologyHosting.ComposedDeclarations(sp) });
        return services;
    }

    /// <summary>identity@1 (<see cref="BoundIdentity"/>) over <typeparamref name="TPort"/>.</summary>
    public static IServiceCollection AddIdentityCapability<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IServiceCollection services) where TPort : class, IIdentityDirectoryPort
    {
        ArgumentNullException.ThrowIfNull(services);
        CapabilityHosting.RemoveDeniedIdentityFallbacks(services);
        services.AddSingleton(new CapabilityHosting.RegisteredPortDescriptor(typeof(IIdentityDirectoryPort), typeof(TPort)));
        services.TryAddSingleton<TPort>();
        services.AddKeyedSingleton<IIdentity>(Capability.Identity.V1Id, (sp, _) => new BoundIdentity(CapabilityHosting.WrapPort(sp.GetRequiredService<TPort>()), sp.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance));
        services.AddKeyedSingleton<IGrants>(Capability.Identity.V1Id, (sp, _) => new BoundIdentity(CapabilityHosting.WrapPort(sp.GetRequiredService<TPort>()), sp.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance));
        services.TryAddSingleton<IIdentity>(sp => sp.GetRequiredKeyedService<IIdentity>(Capability.Identity.V1Id));
        services.TryAddSingleton<IGrants>(sp => sp.GetRequiredKeyedService<IGrants>(Capability.Identity.V1Id));
        return services;
    }

    /// <summary>
    /// identity@1 sessions and description (<see cref="BoundSessions"/>: <see cref="ISessions"/> and
    /// <see cref="IIdentityProvider"/>) over <typeparamref name="TPort"/>. The privileged grants come from the manifests of the
    /// modules the host composed (<see cref="TopologyHosting.UseModuleTopology"/>); with none, every session call is refused.
    /// </summary>
    public static IServiceCollection AddIdentitySessions<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IServiceCollection services) where TPort : class, IIdentitySessionPort
    {
        ArgumentNullException.ThrowIfNull(services);
        CapabilityHosting.RemoveDeniedSessionsFallbacks(services);
        services.TryAddSingleton<TPort>();
        services.TryAddSingleton<IIdentitySessionPort>(sp => sp.GetRequiredService<TPort>());
        services.TryAddSingleton(TopologyHosting.ComposedDeclarations);
        services.AddKeyedSingleton<BoundSessions>(Capability.Identity.V1Id, (sp, _) => new BoundSessions(CapabilityHosting.WrapPort(sp.GetRequiredService<TPort>()), sp.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance, sp.GetRequiredService<ModuleDeclarations>().RequirePrivileged));
        services.AddKeyedSingleton<ISessions>(Capability.Identity.V1Id, (sp, key) => sp.GetRequiredKeyedService<BoundSessions>(key));
        services.AddKeyedSingleton<IIdentityProvider>(Capability.Identity.V1Id, (sp, key) => sp.GetRequiredKeyedService<BoundSessions>(key));
        services.TryAddSingleton<ISessions>(sp => sp.GetRequiredKeyedService<ISessions>(Capability.Identity.V1Id));
        services.TryAddSingleton<IIdentityProvider>(sp => sp.GetRequiredKeyedService<IIdentityProvider>(Capability.Identity.V1Id));
        return services;
    }

    /// <summary>identity@1 sessions and description over <typeparamref name="TPort"/>, on the host builder.</summary>
    public static IHostApplicationBuilder AddIdentitySessions<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IHostApplicationBuilder builder) where TPort : class, IIdentitySessionPort
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddIdentitySessions<TPort>();
        return builder;
    }

    /// <summary>secrets@1 over <typeparamref name="TPort"/>, on the host builder.</summary>
    public static IHostApplicationBuilder AddSecretsCapability<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IHostApplicationBuilder builder) where TPort : class, ISecretVaultPort
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSecretsCapability<TPort>();
        return builder;
    }

    /// <summary>identity@1 over <typeparamref name="TPort"/>, on the host builder.</summary>
    public static IHostApplicationBuilder AddIdentityCapability<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TPort>(this IHostApplicationBuilder builder) where TPort : class, IIdentityDirectoryPort
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddIdentityCapability<TPort>();
        return builder;
    }
}
