using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Modules;

public static class BuiltInServices
{
    // Adds a module's own implementation of a many-valued service at the front of the collection, once. A consumer that
    // asks the last registered first then reaches a host's or a fact's implementation before this one, whether that was
    // registered before or after it, as a TryAdd single registration would have let it.
    public static IServiceCollection AddBuiltIn<TService, [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
        this IServiceCollection services,
        Func<IServiceProvider, TImplementation>? factory = null)
        where TService : class
        where TImplementation : class, TService
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(static d => d.ServiceType == typeof(TService)
            && (d.ImplementationType == typeof(TImplementation) || d.ImplementationFactory?.Method.ReturnType == typeof(TImplementation))))
        {
            return services;
        }

        services.Insert(0, factory is null
            ? ServiceDescriptor.Singleton<TService, TImplementation>()
            : ServiceDescriptor.Singleton<TService, TImplementation>(factory));
        return services;
    }
}
