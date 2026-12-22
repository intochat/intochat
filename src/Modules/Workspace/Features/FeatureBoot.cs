using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Signals;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orleans.Runtime;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Modules.Apps;

[Neuron("apps.reconciler")]
internal sealed class FeatureReconciler(
    IKernel kernel,
    FeatureCatalog catalog,
    FeatureLoader loader,
    ILogger<FeatureReconciler> logger,
    ICapabilityBroker? directory = null,
    IHostApplicationLifetime? lifetime = null,
    IServiceProvider? services = null)
    : DigitalBrain.Neurons.Neuron, IFeatureReconciler
{
    public async Task Reconcile(CancellationToken ct = default)
    {
        using var stop = lifetime is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.ApplicationStopping)
            : null;
        var token = stop?.Token ?? ct;
        token.ThrowIfCancellationRequested();

        var brainId = Id.Brain.Value;
        if (directory is null || await (await directory.Identity(token)).KindOf(brainId, token) != BrainKind.Circle)
        {
            await InstallMissingAsync(brainId, token).ConfigureAwait(true);
            await SeedDefaultBehaviorsAsync(brainId, token).ConfigureAwait(true);
        }

        await ReconcileExistingAppsAsync(brainId, token).ConfigureAwait(true);
    }

    private async Task InstallMissingAsync(string brainId, CancellationToken token)
        => await ShippedInstall.Missing(
            catalog,
            loader,
            brainId,
            async name => await Get<IApp>(HostAppRef.Of(Id.Brain, name).Neuron).Read().WaitAsync(token),
            (error, app) => logger.LogWarning(error, "Default app {App} did not install in brain {Brain}.", app, brainId),
            token,
            logger).ConfigureAwait(true);

    private async Task SeedDefaultBehaviorsAsync(string brainId, CancellationToken token)
    {
        if (GuestSurface.IsGuestPrincipal(brainId)
            || Context.ClassOf("behavior.host") is null
            || services?.GetService<IDefaultBehaviorSeeder>() is not { } seeder)
        {
            return;
        }
        try
        {
            using var kernelScope = services.GetService<EdgeAuthority>()?.EnterKernel(Id.Brain);
            var host = Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey));
            Func<string, IntoChat.OS.Modules.Behaviors.ISkill?>? skillResolver = Context.ClassOf("workspace.skill") is not null
                ? skillId => Brain.Get<IntoChat.OS.Modules.Behaviors.ISkill>(new NeuronId(Id.Brain, "workspace.skill", IScriptCursor.Name(skillId)))
                : null;
            await seeder.EnsureMountedAsync(host, token, skillResolver).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
        {
            logger.LogWarning(error, "Default shipped C# skills could not mount during feature reconciliation for brain {Brain}.", brainId);
        }
    }

    private async Task ReconcileExistingAppsAsync(string brainId, CancellationToken token)
    {
        List<string> names = [];
        await foreach (var instance in kernel.InstancesIn(brainId, kernel.TypeOf(typeof(IApp)), token))
        {
            if (HostAppRef.TryParse(Id.Brain, instance.Key, out var app)) { names.Add(app.Name); }
        }
        foreach (var name in names)
        {
            token.ThrowIfCancellationRequested();
            await ReconcileSingleAppAsync(brainId, name, token).ConfigureAwait(true);
        }
    }

    private async Task ReconcileSingleAppAsync(string brainId, string name, CancellationToken token)
    {
        AppSnapshot snapshot;
        try { snapshot = await Get<IApp>(HostAppRef.Of(Id.Brain, name).Neuron).Read().WaitAsync(token); }
        catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
        { logger.LogWarning(error, "Could not read {Brain}/{App} to reconcile it.", brainId, name); return; }

        if (snapshot.Origin is not { Source: AppSource.Shipped } origin || snapshot.Edited) { return; }
        AppBundle? bundle;
        try { bundle = await catalog.Find(origin.Publisher, origin.Name); }
        catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
        { logger.LogWarning(error, "The features folder could not serve {Owner}/{Name}.", origin.Publisher, origin.Name); return; }

        if (bundle is null)
        { logger.LogWarning("{Brain}/{App} came from {Owner}/{Name}, which the features folder does not carry; it stays at {Version}.", brainId, name, origin.Publisher, origin.Name, origin.Version); return; }
        if (AppVersions.Compare(bundle.Version, origin.Version) <= 0 && !AppInstaller.Unconfirmed(snapshot.Status)) { return; }
        if (!AppConsent.IsEmpty(AppConsent.Added(origin.Consented ?? snapshot.Manifest.Requires, bundle.Manifest.Requires)))
        {
            logger.LogInformation("{Brain}/{App} {Version} asks for more than was accepted; it stays at {Installed} until the person consents.", brainId, name, bundle.Version, origin.Version);
            return;
        }
        try { await loader.Load(brainId, name, bundle, origin, token); }
        catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
        { logger.LogWarning(error, "Reconciling {Brain}/{App} to {Version} failed.", brainId, name, bundle.Version); return; }
        await Publish(new AppReconciled(name, origin.Version, bundle.Version));
    }
}

internal sealed class FeatureBoot(
    IServiceProvider plain,
    FeatureCatalog catalog,
    ILogger<FeatureBoot> logger) : IStartupTask
{
    private Task _loaded = Task.CompletedTask;

    public Task Execute(CancellationToken stopping)
    {
        _loaded = Task.Run(LoadAsync, CancellationToken.None);
        if (plain.GetService<IBrain>() is { } brain)
        {
            _ = Task.Run(() => WatchActivationsAsync(brain, stopping), CancellationToken.None);
        }
        return Task.CompletedTask;
    }

    private async Task WatchActivationsAsync(IBrain brain, CancellationToken stopping)
    {
        try
        {
            await foreach (var impulse in brain.On<Activated>(stopping).ConfigureAwait(false))
            {
                if (stopping.IsCancellationRequested || impulse.Source is not { } publisher) { continue; }
                var brainId = publisher.Brain.Value;
                _ = Task.Run(() => ReconcileAsync(brainId, stopping), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
    }

    private async Task LoadAsync()
    {
        try
        {
            var loaded = await catalog.Bundles();
            logger.LogInformation("Loaded {Count} shipped apps.", loaded.Count);
            foreach (var failure in await catalog.Failures())
            { logger.LogError("Feature {Owner}/{Name} {Version} was skipped: {Reason}", failure.Owner, failure.Name, failure.Version, failure.Reason); }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { logger.LogError(error, "The shipped apps did not load."); }
    }

    private async Task ReconcileAsync(string brainId, CancellationToken stopping)
    {
        if (stopping.IsCancellationRequested) { return; }
        var edge = plain.GetService<EdgeAuthority>();
        try
        {
            using var module = edge?.Enter(edge.Module("apps.feature-boot", new BrainId(brainId)));
            await _loaded.WaitAsync(stopping);
            await SiloNeurons.Get<IFeatureReconciler>(plain, IFeatureReconciler.Key(brainId)).Reconcile(stopping);
        }
        catch (OperationCanceledException ex) when (stopping.IsCancellationRequested)
        { logger.LogDebug(ex, "Feature reconciliation cancelled during shutdown for brain {Brain}.", brainId); }
        catch (Exception error) when (error is not OperationCanceledException && !stopping.IsCancellationRequested)
        { logger.LogWarning(error, "Reconciling features for brain {Brain} failed.", brainId); }
    }
}

internal sealed class FeatureBootLifecycle(IServiceProvider services) : ILifecycleParticipant<ISiloLifecycle>, IDisposable
{
    private CancellationTokenSource? _stopping;

    public void Participate(ISiloLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        lifecycle.Subscribe<FeatureBootLifecycle>(ServiceLifecycleStage.Active,
            _ =>
            {
                var appStopping = services.GetService<IHostApplicationLifetime>()?.ApplicationStopping;
                _stopping = appStopping is { CanBeCanceled: true } token
                    ? CancellationTokenSource.CreateLinkedTokenSource(token)
                    : new CancellationTokenSource();
                return ActivatorUtilities.CreateInstance<FeatureBoot>(services).Execute(_stopping.Token);
            },
            _ =>
            {
                _stopping?.Cancel();
                return Task.CompletedTask;
            });
    }

    public void Dispose() => _stopping?.Dispose();
}
