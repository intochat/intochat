using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Directory;
using IntoChat.Modules.Identity.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Identity.Directory;

public interface IIdentityDirectoryStore
{
    ValueTask<DirectoryState> LoadAsync(CancellationToken cancellationToken = default);
    ValueTask SaveAsync(DirectoryState state, CancellationToken cancellationToken = default);
}

public sealed class InMemoryIdentityDirectoryStore(DirectoryState? initial = null) : IIdentityDirectoryStore
{
    private DirectoryState _state = initial ?? new DirectoryState();

    public ValueTask<DirectoryState> LoadAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Volatile.Read(ref _state));

    public ValueTask SaveAsync(DirectoryState state, CancellationToken cancellationToken = default)
    {
        Volatile.Write(ref _state, state);
        return ValueTask.CompletedTask;
    }
}

public static class OsDirectoryHosting
{
    public static IServiceCollection AddOsDirectoryPort(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IIdentityDirectoryStore, InMemoryIdentityDirectoryStore>();
        services.TryAddSingleton(sp => new OsIdentityDirectory(
            sp.GetRequiredService<IIdentityDirectoryStore>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ICallerAmbient>(),
            sp.GetService<CallerAuthority>(),
            sp.GetService<EphemeralBrainRegistry>(),
            sp.GetService<IBrainBirths>(),
            sp.GetService<IOptions<AuthOptions>>(),
            sp.GetService<IDirectoryChangeObserver>(),
            sp.GetService<ILogger<OsIdentityDirectory>>(),
            sp.GetService<IGrainFactory>()));
        services.TryAddSingleton<IIdentityDirectoryPort>(sp => sp.GetRequiredService<OsIdentityDirectory>());
        services.TryAddSingleton<IIdentityClient>(sp => sp.GetRequiredService<OsIdentityDirectory>());
        return services;
    }
}
