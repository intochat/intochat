using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel;

internal sealed class OsWorkspaceRoot(
    INeuronProxies brain, IBrainObserver kernel, AppInstaller installer, ILogger<OsWorkspaceRoot> logger,
    IOptions<OsAppsOptions> options, FeatureCatalog catalog, FeatureLoader loader,
    ICapabilityBroker capabilities, IDefaultBehaviorSeeder? behaviorSeeder = null) : IUiRootProvider
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _reconcileGates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _reconciledBrains = new(StringComparer.Ordinal);

    public string? ShellMode => "desktop";

    private T Neuron<T>(string relative) where T : class => brain.Get<T>($"{BrainScope.CurrentId()}/{relative}");

    public async Task<ViewRef> Connect(CancellationToken cancellationToken)
    {
        var scope = BrainScope.CurrentId();
        var brainId = new BrainId(scope);
        await EnsureBrainReconciledAsync(scope, brainId, cancellationToken).ConfigureAwait(false);
        await EnsureTrustedInoRootAsync(scope).ConfigureAwait(false);
        await SeedInitialWorkspaceWindowAsync(scope, brainId).ConfigureAwait(false);
        return new(UIVocabulary.ViewType, IntoChat.OS.Host.Primitives.AppRef.Of(brainId, "ino").ViewKey);
    }

    private async Task EnsureBrainReconciledAsync(string scope, BrainId brainId, CancellationToken ct)
    {
        if (_reconciledBrains.ContainsKey(scope)) { return; }
        var gate = _reconcileGates.GetOrAdd(scope, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_reconciledBrains.ContainsKey(scope)) { return; }
            await ReconcileAppsAsync(scope, brainId, ct).ConfigureAwait(false);
            await MountDefaultBehaviorsAsync(scope, brainId, ct).ConfigureAwait(false);
            _reconciledBrains[scope] = 1;
        }
        finally { _ = gate.Release(); }
    }

    private async Task ReconcileAppsAsync(string scope, BrainId brainId, CancellationToken ct)
    {
        if (await (await capabilities.Identity(ct)).KindOf(scope, ct) != BrainKind.Circle)
        {
            await ShippedInstall.Missing(catalog, loader, scope, async name => await Neuron<IApp>($"apps/{name}").Read(),
                (error, app) => logger.LogWarning(error, "Default app {App} did not install in {Brain}.", app, scope), ct);
        }

        var shipped = await catalog.BootSet();
        await foreach (var instance in kernel.Instances<IApp>(ct))
        {
            if (IntoChat.OS.Host.Primitives.AppRef.TryParse(brainId, instance.Key, out var appRef))
            {
                await TryUpdateShippedAppAsync(appRef, shipped, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task TryUpdateShippedAppAsync(IntoChat.OS.Host.Primitives.AppRef appRef, IReadOnlyList<(string Publisher, string Name)> shipped, CancellationToken ct)
    {
        var name = appRef.Name;
        var app = await Neuron<IApp>(appRef.RelativePath).Read();
        if (app.Edited || app.Origin is not { Source: AppSource.Shipped } origin || !options.Value.TrustedPublishers.Contains(origin.Publisher)) { return; }
        if (!shipped.Any(item => string.Equals(item.Publisher, origin.Publisher, StringComparison.Ordinal) && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))) { return; }
        try
        {
            var outcome = await installer.Update(new(name), ct);
            if (outcome.Status != AppInstallStatus.Ok) { logger.LogInformation("App {App} has an update that asks for more; its installed version was retained until the person consents.", name); }
        }
        catch (Exception error) when (error is not OperationCanceledException) { logger.LogWarning(error, "App {App} could not migrate its view; its installed version was retained.", name); }
    }

    private async Task MountDefaultBehaviorsAsync(string scope, BrainId brainId, CancellationToken ct)
    {
        if (behaviorSeeder is null) { return; }
        try
        {
            var behaviorHost = brain.Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey));
            await behaviorSeeder.EnsureMountedAsync(behaviorHost, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException) { logger.LogWarning(error, "Default Ino behaviors could not mount on connect in {Brain}.", scope); }
    }

    private async Task EnsureTrustedInoRootAsync(string scope)
    {
        if (!ShippedApps.Is(await Neuron<IApp>("apps/ino").Read(), "ino", options.Value.TrustedPublishers))
        {
            logger.LogWarning("The app named ino in {Brain} is not the shipped Ino shell; refusing to open root view.", scope);
            throw new UnauthorizedAccessException($"The app named ino in {scope} is not the shipped Ino shell.");
        }
    }

    private async Task SeedInitialWorkspaceWindowAsync(string scope, BrainId brainId)
    {
        try
        {
            var workspace = brain.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, "main"));
            if ((await workspace.Read()).OpenViews.Length == 0) { await workspace.OpenWindow("ino"); }
        }
        catch (Exception error) when (error is not OperationCanceledException) { logger.LogDebug(error, "Initial workspace window seed skipped in {Brain}.", scope); }
    }
}
