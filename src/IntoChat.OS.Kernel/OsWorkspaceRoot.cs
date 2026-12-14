using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.Options;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Kernel;

// Deployment only. The installed Workspace program composes every visible control.
internal sealed class OsWorkspaceRoot(INeuronProxies brain, IBrainObserver kernel, AppInstaller installer, ILogger<OsWorkspaceRoot> logger,
    IOptions<OsAppsOptions> options, FeatureCatalog catalog, FeatureLoader loader,
    ICapabilityBroker capabilities, IntoChat.OS.Modules.Apps.Scripts.IDefaultBehaviorSeeder? behaviorSeeder = null) : IUiRootProvider
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _reconcileGates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _reconciledBrains = new(StringComparer.Ordinal);

    public string? ShellMode => "desktop";

    private T Neuron<T>(string relative) where T : class => brain.Get<T>($"{BrainScope.CurrentId()}/{relative}");

    public async Task<ViewRef> Connect(CancellationToken cancellationToken)
    {
        var scope = BrainScope.CurrentId();
        var brainId = new BrainId(scope);
        if (!_reconciledBrains.ContainsKey(scope))
        {
            var gate = _reconcileGates.GetOrAdd(scope, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken);
            try
            {
                if (!_reconciledBrains.ContainsKey(scope))
                {
                    // The same set a new brain is born with: the shipped catalog plus ShippedApps.Roots. Legacy circle brains get no deploy or install.
                    if (await (await capabilities.Identity(cancellationToken)).KindOf(scope, cancellationToken) != BrainKind.Circle)
                    {
                        await ShippedInstall.Missing(catalog, loader, scope, async name => await Neuron<IApp>($"apps/{name}").Read(),
                            (error, app) => logger.LogWarning(error, "Default app {App} did not install in {Brain}.", app, scope), cancellationToken);
                    }
                    // Explicitly preserve personal programs. The common updater preserves settings and connections.
                    var shipped = await catalog.BootSet();
                    await foreach (var instance in kernel.Instances<IApp>(cancellationToken))
                    {
                        if (!IntoChat.OS.Host.Primitives.AppRef.TryParse(brainId, instance.Key, out var appRef)) { continue; }
                        var name = appRef.Name;
                        var app = await Neuron<IApp>(appRef.RelativePath).Read();
                        if (app.Edited || app.Origin is not { Source: AppSource.Shipped } origin || !options.Value.TrustedPublishers.Contains(origin.Publisher)) { continue; }
                        if (!shipped.Any(item => string.Equals(item.Publisher, origin.Publisher, StringComparison.Ordinal) && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))) { continue; }
                        // Never widens: an update that asks for more waits, at the installed version, for the person's consent in Apps.
                        try
                        {
                            var outcome = await installer.Update(new(name), cancellationToken);
                            if (outcome.Status != AppInstallStatus.Ok)
                            { logger.LogInformation("App {App} has an update that asks for more; its installed version was retained until the person consents.", name); }
                        }
                        catch (Exception error) when (error is not OperationCanceledException)
                        { logger.LogWarning(error, "App {App} could not migrate its view; its installed version was retained.", name); }
                    }

                    if (behaviorSeeder is not null)
                    {
                        try
                        {
                            var behaviorHost = brain.Get<IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost>(
                                new NeuronId(brainId, "behavior.host", IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost.DefaultKey));
                            await behaviorSeeder.EnsureMountedAsync(behaviorHost, cancellationToken);
                        }
                        catch (Exception error) when (error is not OperationCanceledException)
                        {
                            logger.LogWarning(error, "Default Ino behaviors could not mount on connect in {Brain}.", scope);
                        }
                    }

                    _reconciledBrains[scope] = 1;
                }
            }
            finally
            {
                gate.Release();
            }
        }
        // Ino's view is the root shell surface. Only the shipped Ino app is trusted as root.
        var ino = Neuron<IApp>("apps/ino");
        if (!ShippedApps.Is(await ino.Read(), "ino", options.Value.TrustedPublishers))
        {
            logger.LogWarning("The app named ino in {Brain} is not the shipped Ino shell; refusing to open root view.", scope);
            throw new UnauthorizedAccessException($"The app named ino in {scope} is not the shipped Ino shell.");
        }
        try
        {
            var workspace = brain.Get<IntoChat.OS.Modules.Flutter.Workspace.IWorkspace>(
                new NeuronId(brainId, IntoChat.OS.Modules.Flutter.Workspace.IWorkspace.Type, "main"));
            var wsState = await workspace.Read();
            if (wsState.OpenViews.Length == 0)
            {
                await workspace.OpenWindow("ino");
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Initial workspace window seed skipped in {Brain}.", scope);
        }
        return new(UIVocabulary.ViewType, IntoChat.OS.Host.Primitives.AppRef.Of(brainId, "ino").ViewKey);
    }
}
