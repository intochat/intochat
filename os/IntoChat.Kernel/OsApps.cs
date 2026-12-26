using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Neurons;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Kernel;

public sealed record OsApp(string Publisher, string Name);

public sealed class OsAppsOptions
{
    public IList<OsApp> Apps { get; } = [];
    public IList<string> TrustedPublishers { get; } = ["os"];
}

public static class OsAppsHosting
{
    private sealed class OsAppsRegistered;

    public static IServiceCollection AddOperatingSystemApps(this IServiceCollection services, Action<OsAppsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(OsAppsRegistered)))
        {
            if (configure is not null) { _ = services.Configure(configure); }
            return services;
        }

        _ = services.AddSingleton<OsAppsRegistered>();
        return services.AddOperatingSystemBoot(configure);
    }

    public static IServiceCollection AddOperatingSystemBoot(this IServiceCollection services, Action<OsAppsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (configure is not null) { _ = services.Configure(configure); }
        _ = services.AddOptions<OsAppsOptions>();
        services.Replace(ServiceDescriptor.Singleton<IBrainRouteInitializer, OsBootBrainRouteInitializer>());
        return services;
    }
}

internal sealed partial class OsBootBrainRouteInitializer(
    INeuronProxies proxies,
    CallerAuthority edge,
    ICallerAmbient callers,
    ILogger<OsBootBrainRouteInitializer> logger) : IBrainRouteInitializer
{
    private readonly ConcurrentDictionary<string, Lazy<Task>> _initialized = new(StringComparer.Ordinal);

    public async ValueTask InitializeAsync(string accountId, string brainId, CancellationToken cancellationToken = default)
    {
        var scope = new BrainId(brainId).Value;
        var current = callers.Current;
        var initializing = _initialized.GetOrAdd(scope, _ => new Lazy<Task>(() => InitializeCoreAsync(accountId, scope, current)));
        try { await initializing.Value.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnBestEffortBrainInit(logger, error);
            _ = _initialized.TryRemove(new KeyValuePair<string, Lazy<Task>>(scope, initializing));
        }
    }

    private async Task InitializeCoreAsync(string accountId, string scope, Caller? capturedCaller)
    {
        var scopedCaller = capturedCaller is { Brain.Value: var callerBrain, Actor: Actor.Person } && string.Equals(callerBrain, scope, StringComparison.Ordinal)
            ? capturedCaller
            : edge.Person(accountId, accountId, new BrainId(scope));
        using var _ = edge.Enter(scopedCaller);
        var brain = proxies.Get<IBrainLifecycle>(IBrainLifecycle.Key(scope));
        await brain.Create(new Owner(accountId)).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort brain initialization failed.")]
    private static partial void WarnBestEffortBrainInit(ILogger logger, Exception error);
}
