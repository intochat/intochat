using System.Reflection;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

internal static class CapabilityPortDiscovery
{
    internal sealed record RegisteredPortDescriptor(Type ServiceType, Type PortType);

    internal static void CapturePortDescriptors(IServiceCollection services)
    {
        for (var i = 0; i < services.Count; i++)
        {
            var descriptor = services[i];
            if (descriptor.IsKeyedService || !IsTrackedPortService(descriptor.ServiceType))
            {
                continue;
            }

            if (ResolvePortType(descriptor) is not { } portType)
            {
                continue;
            }

            var exists = services.Any(existing =>
                existing.ServiceType == typeof(RegisteredPortDescriptor)
                && existing.ImplementationInstance is RegisteredPortDescriptor r
                && r.ServiceType == descriptor.ServiceType
                && r.PortType == portType);
            if (!exists)
            {
                _ = services.AddSingleton(new RegisteredPortDescriptor(descriptor.ServiceType, portType));
            }
        }
    }

    private static bool IsTrackedPortService(Type serviceType)
        => serviceType == typeof(ISecretVaultPort)
            || serviceType == typeof(IIdentityDirectoryPort)
            || serviceType == typeof(ICapabilityConnections);

    private static Type? ResolvePortType(ServiceDescriptor descriptor)
    {
        if (descriptor.ImplementationType is { IsInterface: false, IsAbstract: false } implType) { return implType; }
        if (descriptor.ImplementationInstance is { } instance) { return instance.GetType(); }
        if (descriptor.ImplementationFactory?.Method.ReturnType is { IsInterface: false, IsAbstract: false } retType && retType != typeof(object)) { return retType; }
        return null;
    }

    internal static IEnumerable<Assembly> RegisteredPortAssemblies(IServiceProvider services)
    {
        foreach (var (serviceType, portType) in EnumerateActivePorts(services, includeConnections: true))
        {
            yield return portType.Assembly;
            if (serviceType == typeof(IIdentityDirectoryPort)) { yield return typeof(IIdentity).Assembly; }
            else if (serviceType == typeof(ICapabilityConnections)) { yield return typeof(ICapabilityConnections).Assembly; }
        }
    }

    internal static IEnumerable<Type> RegisteredPortModules(IServiceProvider services)
    {
        foreach (var (_, portType) in EnumerateActivePorts(services, includeConnections: false))
        {
            foreach (var module in SameNamespaceModules(portType)) { yield return module; }
        }
    }

    private static IEnumerable<(Type ServiceType, Type PortType)> EnumerateActivePorts(IServiceProvider services, bool includeConnections)
    {
        var (hasDirectory, hasVault, hasConnections) = (false, false, false);
        foreach (var descriptor in services.GetServices<RegisteredPortDescriptor>())
        {
            if (descriptor.ServiceType == typeof(IIdentityDirectoryPort)) { hasDirectory = true; yield return (descriptor.ServiceType, descriptor.PortType); }
            else if (descriptor.ServiceType == typeof(ISecretVaultPort)) { hasVault = true; yield return (descriptor.ServiceType, descriptor.PortType); }
            else if (includeConnections && descriptor.ServiceType == typeof(ICapabilityConnections)) { hasConnections = true; yield return (descriptor.ServiceType, descriptor.PortType); }
        }

        foreach (var fallback in EnumerateServiceFallbacks(services, includeConnections, hasDirectory, hasVault, hasConnections))
        {
            yield return fallback;
        }
    }

    private static IEnumerable<(Type ServiceType, Type PortType)> EnumerateServiceFallbacks(
        IServiceProvider services, bool includeConnections, bool hasDirectory, bool hasVault, bool hasConnections)
    {
        if (!hasDirectory && services.GetService<IIdentityDirectoryPort>() is { } directory && !ReferenceEquals(directory, DeniedIdentityDirectoryPort.Instance))
        {
            yield return (typeof(IIdentityDirectoryPort), (directory is PlatformIdentityDirectoryPort platform ? platform.Inner : directory).GetType());
        }

        if (!hasVault && services.GetService<ISecretVaultPort>() is { } vault && !ReferenceEquals(vault, DeniedSecretVaultPort.Instance))
        {
            yield return (typeof(ISecretVaultPort), vault.GetType());
        }

        if (includeConnections && !hasConnections && services.GetService<ICapabilityConnections>() is { } connections && !ReferenceEquals(connections, DeniedCapabilityConnections.Instance))
        {
            yield return (typeof(ICapabilityConnections), connections.GetType());
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Module classes are preserved at compile time by AotPreservationGenerator.")]
    private static IEnumerable<Type> SameNamespaceModules(Type portType)
    {
        var ns = portType.Namespace;
        if (string.IsNullOrEmpty(ns)) { yield break; }

        Type[] types;
        try { types = portType.Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = [.. ex.Types.OfType<Type>()]; }

        foreach (var type in types)
        {
            if (type is { IsClass: true, IsAbstract: false }
                && string.Equals(type.Namespace, ns, StringComparison.Ordinal)
                && typeof(DigitalBrain.Modules.Module).IsAssignableFrom(type)
                && type.IsDefined(typeof(DigitalBrain.Modules.ModuleAttribute), inherit: false))
            {
                yield return type;
            }
        }
    }
}
