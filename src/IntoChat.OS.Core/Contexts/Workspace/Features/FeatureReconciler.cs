using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Signals;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;

namespace IntoChat.OS.Modules.Apps;

// Installs every app in the shipped catalog (and each ShippedApps root) that this brain does
// not already have, then brings unedited shipped copies to the catalog's version through the
// loader, the same path AppInstaller.Update takes. A copy the person edited, or that came from
// a person's brain, is untouched. One app failing must not keep the others from catching up.
// A circle brain (R125) is born with its room only, so the install is skipped; updates still run.
// A plain neuron (06-08), reading the brain's plain apps.
[DigitalBrain.Neurons.Neuron("apps.reconciler")]
internal sealed class FeatureReconciler(
    IKernel kernel, FeatureCatalog catalog, FeatureLoader loader, ILogger<FeatureReconciler> logger,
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
        // A circle is born with its room only (R125). Every other brain receives the catalog's apps.
        if (directory is null || await (await directory.Identity(token)).KindOf(brainId, token) != BrainKind.Circle)
        {
            await ShippedInstall.Missing(catalog, loader, brainId, async name =>
                await Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, name).Neuron).Read().WaitAsync(token),
                (error, app) => logger.LogWarning(error, "Default app {App} did not install in brain {Brain}.", app, brainId), token, logger);

            if (!GuestSurface.IsGuestPrincipal(brainId)
                && Context.ClassOf("behavior.host") is not null
                && services?.GetService<IDefaultBehaviorSeeder>() is { } seeder)
            {
                try
                {
                    using var kernelScope = services.GetService<EdgeAuthority>()?.EnterKernel(Id.Brain);
                    var host = Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey));
                    Func<string, IntoChat.OS.Modules.Behaviors.ISkill?>? skillResolver = Context.ClassOf("workspace.skill") is not null
                        ? skillId => Brain.Get<IntoChat.OS.Modules.Behaviors.ISkill>(new NeuronId(Id.Brain, "workspace.skill", IScriptCursor.Name(skillId)))
                        : null;
                    await seeder.EnsureMountedAsync(host, token, skillResolver);
                }
                catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
                {
                    logger.LogWarning(error, "Default shipped C# skills could not mount during feature reconciliation for brain {Brain}.", brainId);
                }
            }
        }
        // Reconciling runs on the brain's activation, with no caller: it names its own brain.
        List<string> names = [];
        await foreach (var instance in kernel.InstancesIn(brainId, kernel.TypeOf(typeof(IApp)), token)) { if (IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, instance.Key, out var app)) { names.Add(app.Name); } }
        foreach (var name in names)
        {
            token.ThrowIfCancellationRequested();
            AppSnapshot snapshot;
            try { snapshot = await Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, name).Neuron).Read().WaitAsync(token); }
            catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
            { logger.LogWarning(error, "Could not read {Brain}/{App} to reconcile it.", brainId, name); continue; }
            if (snapshot.Origin is not { Source: AppSource.Shipped } origin) { continue; }
            if (snapshot.Edited) { continue; }
            AppBundle? bundle;
            try { bundle = await catalog.Find(origin.Publisher, origin.Name); }
            catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
            { logger.LogWarning(error, "The features folder could not serve {Owner}/{Name}.", origin.Publisher, origin.Name); continue; }
            if (bundle is null)
            { logger.LogWarning("{Brain}/{App} came from {Owner}/{Name}, which the features folder does not carry; it stays at {Version}.", brainId, name, origin.Publisher, origin.Name, origin.Version); continue; }
            if (AppVersions.Compare(bundle.Version, origin.Version) <= 0 && !AppInstaller.Unconfirmed(snapshot.Status)) { continue; }
            // Activation never widens: a release asking for more than the copy's consent waits for the person in Apps.
            if (!AppConsent.IsEmpty(AppConsent.Added(origin.Consented ?? snapshot.Manifest.Requires, bundle.Manifest.Requires)))
            {
                logger.LogInformation("{Brain}/{App} {Version} asks for more than was accepted; it stays at {Installed} until the person consents.",
                    brainId, name, bundle.Version, origin.Version);
                continue;
            }
            try { await loader.Load(brainId, name, bundle, origin, token); }
            catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
            { logger.LogWarning(error, "Reconciling {Brain}/{App} to {Version} failed.", brainId, name, bundle.Version); continue; }
            await Publish(new AppReconciled(name, origin.Version, bundle.Version));
        }
    }
}
