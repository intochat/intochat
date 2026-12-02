using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace IntoChat.OS.Modules.Apps;

// The one load path for a feature bundle into a brain, whatever the source: the shipped catalog,
// a person's Marketplace listing, or an app the Creator published. A new app is imported, an
// existing one has its program replaced (settings, connections and data stay); either way the
// copy remembers where it came from. Whether a load is allowed is the caller's policy.
public sealed class FeatureLoader(IServiceProvider plain)
{
    public Task<AppSnapshot> Create(string brain, string name, AppBundle bundle, AppOrigin origin, AppInstallReceipt installation, CancellationToken ct)
        => AppIn(brain, name).Import(bundle with { Name = name }, origin, installation).WaitAsync(ct);

    public async Task<AppSnapshot> Load(string brain, string name, AppBundle bundle, AppOrigin origin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(origin);
        using var span = FeatureCatalog.Telemetry.StartActivity("feature.assign");
        span?.SetTag("feature.brain", brain);
        span?.SetTag("feature.owner", origin.Publisher);
        span?.SetTag("feature.name", name);
        span?.SetTag("feature.version", bundle.Version);
        IApp target = AppIn(brain, name);
        var named = bundle with { Name = name };
        // The origin travels with the program in one write: a deploy that fails or outlasts this
        // call still leaves a copy that knows where it came from, and the next load finishes it.
        var held = origin with { Version = bundle.Version };
        return (await target.Read().WaitAsync(ct)).Manifest.Title.Length == 0
            ? await target.Import(named, held).WaitAsync(ct)
            : await target.Replace(named, held).WaitAsync(ct);
    }

    private IApp AppIn(string brain, string name)
    {
        var brainId = new BrainId(brain);
        var key = IntoChat.OS.Host.Primitives.AppRef.Of(brainId, name).Key;
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IApp>(new NeuronId(brainId, IntoChat.OS.Host.Primitives.AppGrainType.Name, key))
            : SiloNeurons.Get<IApp>(plain, key);
    }
}
