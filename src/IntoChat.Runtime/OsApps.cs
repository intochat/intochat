using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http;
using IntoChat.Signals;
using IntoChat.Host.Brains;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Flutter;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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
        services.TryAddSingleton<IUiRootProvider, OsWorkspaceRoot>();
        return services.AddOperatingSystemBoot(configure);
    }

    public static IServiceCollection AddOperatingSystemBoot(this IServiceCollection services, Action<OsAppsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (configure is not null) { _ = services.Configure(configure); }
        _ = services.AddOptions<OsAppsOptions>();
        services.TryAddSingleton<OsDefaults>();
        services.Replace(ServiceDescriptor.Singleton<IBrainRouteInitializer, OsBootBrainRouteInitializer>());
        return services;
    }
}

internal sealed partial class OsBootBrainRouteInitializer(
    IIntoChatOSBrains brains,
    OsDefaults defaults,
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
        var brain = brains.Get<IBrainLifecycle>(IBrainLifecycle.Key(scope));
        await brain.Create(new Owner(accountId)).ConfigureAwait(false);
        await defaults.Created(scope, new Created(new Owner(accountId)), CancellationToken.None).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "best-effort brain initialization failed")]
    private static partial void WarnBestEffortBrainInit(ILogger logger, Exception exception);
}

internal sealed class OsDefaults(
    IIntoChatOSBrains brains, AppInstaller installer, IOptions<OsAppsOptions> options, ILogger<OsDefaults> logger,
    IIdentity identity, FeatureCatalog catalog, FeatureLoader loader)
{
    public async Task Created(string brainId, Created created, CancellationToken cancellationToken)
    {
        _ = created;
        if (await identity.KindOf(brainId, cancellationToken) == BrainKind.Circle) { return; }
        await ShippedInstall.Missing(catalog, loader, brainId,
            async name => await brains.Get<IApp>(IntoChat.Host.Primitives.AppRef.Of(new BrainId(brainId), name).Key).Read().WaitAsync(cancellationToken),
            (error, app) => logger.LogWarning(error, "Default app {App} did not install in brain {Brain}.", app, brainId), cancellationToken);
        var shipped = await catalog.BootSet();
        foreach (var app in options.Value.Apps)
        {
            if (shipped.Any(item => item.Publisher == app.Publisher && item.Name == app.Name)) { continue; }
            await TryInstallExtraDefaultAsync(brainId, app, cancellationToken);
        }
    }

    private async Task TryInstallExtraDefaultAsync(string brainId, OsApp app, CancellationToken cancellationToken)
    {
        try
        {
            if ((await brains.Get<IApp>(IntoChat.Host.Primitives.AppRef.Of(new BrainId(brainId), app.Name).Key).Read().WaitAsync(cancellationToken)).Manifest.Title.Length == 0)
            {
                await InstallDefault(app, cancellationToken);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning(error, "Default app {Publisher}/{App} did not install in brain {Brain}.", app.Publisher, app.Name, brainId);
        }
    }

    private async Task InstallDefault(OsApp app, CancellationToken cancellationToken)
    {
        AppInstallRequest Request(AppRequirements? requires) => new(new(app.Publisher, app.Name), AppConsent.Of(requires), Guid.Empty);
        var outcome = await installer.Install(Request(null), cancellationToken);
        if (outcome is { Status: AppInstallStatus.NeedsConsent, Requires: { } requires } && requires.SemanticTypes is not { Length: > 0 })
        {
            outcome = await installer.Install(Request(requires), cancellationToken);
        }

        if (outcome.Status != AppInstallStatus.Ok)
        {
            throw new InvalidOperationException($"Default app {app.Publisher}/{app.Name} needs the person's consent: {outcome.Message}");
        }
    }
}
