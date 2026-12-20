using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Signals;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel;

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
        _ = services.AddSingleton(new CompiledAppsRegistration(typeof(SettingsApp).Assembly, [typeof(SettingsApp)]));
        _ = services.AddSingleton(new CompiledAppsRegistration(typeof(IntoChat.OS.Apps.Creator.CreatorApp).Assembly));
        services.TryAddSingleton<OsDefaults>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<DigitalBrain.Brains.ICreationHandler, OsDefaults>(provider => provider.GetRequiredService<OsDefaults>()));
        return services;
    }
}

internal sealed class OsDefaults(
    IIntoChatOSBrains brains, AppInstaller installer, IOptions<OsAppsOptions> options, ILogger<OsDefaults> logger,
    ICapabilityBroker capabilities, FeatureCatalog catalog, FeatureLoader loader) : DigitalBrain.Brains.ICreationHandler
{
    public async Task Created(string brainId, Created created, CancellationToken cancellationToken)
    {
        if (await (await capabilities.Identity(cancellationToken)).KindOf(brainId, cancellationToken) == BrainKind.Circle) { return; }
        await ShippedInstall.Missing(catalog, loader, brainId,
            async name => await brains.Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brainId), name).Key).Read().WaitAsync(cancellationToken),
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
            if ((await brains.Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brainId), app.Name).Key).Read().WaitAsync(cancellationToken)).Manifest.Title.Length == 0)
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
