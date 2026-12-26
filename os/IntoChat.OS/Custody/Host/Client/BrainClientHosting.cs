using IntoChat.Sdk.Identity;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Host.Orleans;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Signals.Watch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Client;

public static class BrainClientHosting
{
    public static IServiceCollection AddIntoChatOSClient(this IServiceCollection services)
    {
        Configuration.IntoChatOSHostConventions.EnsureRegistered();
        services.TryAddSingleton<HostBrainProvider>();
        services.TryAddSingleton<IIntoChatOSBrains>(static sp => sp.GetRequiredService<HostBrainProvider>());
        services.TryAddSingleton<IBrainRouteInitializer, NoOpBrainRouteInitializer>();
        services.AddNeuronProxies();
        return services;
    }
}

internal sealed class HostBrainProvider : IIntoChatOSBrains
{
    public ISignalWatch Open(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        return new EmptySignalWatch();
    }

    private sealed class EmptySignalWatch : ISignalWatch
    {
        public async IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
            where T : Signal
        {
            ArgumentNullException.ThrowIfNull(neuron);
            ArgumentNullException.ThrowIfNull(onSubscribed);
            await onSubscribed().ConfigureAwait(false);
            yield break;
        }
    }
}

internal sealed class NoOpBrainRouteInitializer : IBrainRouteInitializer
{
    public ValueTask InitializeAsync(string accountId, string brainId, CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}
