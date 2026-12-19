using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans;

public interface IClusterStoreRegistration
{
    void Register(ISiloBuilder silo);
}

public static class ClusterStoreHosting
{
    public const string HookName = nameof(UseClusterStore) + " (or an " + nameof(IClusterStoreRegistration) + " service instance)";

    public static IHostApplicationBuilder UseClusterStore(this IHostApplicationBuilder builder, IClusterStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(registration);
        builder.Services.AddSingleton(registration);
        return builder;
    }

    public static IHostApplicationBuilder UseClusterStore(this IHostApplicationBuilder builder, Action<ISiloBuilder> register)
    {
        ArgumentNullException.ThrowIfNull(register);
        return builder.UseClusterStore(new DelegateRegistration(register));
    }

    public static bool HasClusterStore(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Registrations(services).Count > 0;
    }

    internal static IReadOnlyList<IClusterStoreRegistration> Registrations(IServiceCollection services)
        => [.. services.Where(d => d.ServiceType == typeof(IClusterStoreRegistration) && !d.IsKeyedService)
            .Select(d => d.ImplementationInstance).OfType<IClusterStoreRegistration>()];

    private sealed class DelegateRegistration(Action<ISiloBuilder> register) : IClusterStoreRegistration
    {
        public void Register(ISiloBuilder silo) => register(silo);
    }
}
