using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class CapabilityScreenActivator(
    IServiceProvider services,
    MarketplaceView marketplace,
    FeatureLoader loader,
    FeatureCatalog catalog,
    ILogger logger)
{
    public async Task ActivateScreenAsync(
        string scope, string screenKey, string publisher, string version, string summary,
        string? icon, string? category, string fallbackCategory, string fallbackTitle, CancellationToken ct)
    {
        if (await catalog.Find(ShippedApps.Publisher, screenKey).ConfigureAwait(true) is { } shipped)
        {
            await loader.Load(scope, screenKey, shipped, new AppOrigin(ShippedApps.Publisher, new AppSource.Shipped(), screenKey, shipped.Version), ct).ConfigureAwait(true);
            return;
        }
        if (await marketplace.Read(publisher, screenKey, ct).ConfigureAwait(true) is { } listed
            && await marketplace.ReadBundle(listed, ct).ConfigureAwait(true) is { } listedBundle)
        {
            await loader.Load(scope, screenKey, listedBundle, new AppOrigin(listed.Publisher, listed.Source, screenKey, listedBundle.Version), ct).ConfigureAwait(true);
            return;
        }
        if (services.GetService<INeuronProxies>() is not { } proxies) { return; }
        var existing = await ReadAppAsync(scope, screenKey, ct).ConfigureAwait(true);
        if (existing.Manifest.Title.Length > 0) { return; }
        var title = string.Join(' ', screenKey.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (string.IsNullOrWhiteSpace(title)) { title = fallbackTitle; }
        var bundle = new AppBundle(screenKey, version,
            new AppManifest(title, summary, [], [], [], Icon: icon, Category: string.IsNullOrWhiteSpace(category) ? fallbackCategory : category),
            string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var origin = new AppOrigin(publisher, new AppSource.Brain(publisher, scope), screenKey, version);
        _ = await AppIn(proxies, scope, screenKey).Import(bundle, origin).WaitAsync(ct).ConfigureAwait(true);
    }

    public async Task<AppSnapshot> ReadAppAsync(string scope, string name, CancellationToken ct)
        => services.GetService<INeuronProxies>() is { } proxies
            ? await AppIn(proxies, scope, name).Read().WaitAsync(ct).ConfigureAwait(true)
            : new("", new AppManifest("", "", [], [], []), "", new(), new(), new(), "0.0.0", default, [], []);

    public async Task DeleteAppAsync(string scope, string name, CancellationToken ct)
    {
        if (services.GetService<INeuronProxies>() is { } proxies)
        {
            await AppIn(proxies, scope, name).Delete().WaitAsync(ct).ConfigureAwait(true);
        }
    }

    public T? Resolve<T>(string scope, string type, string key) where T : class
    {
        var id = new NeuronId(new BrainId(scope), type, key);
        try { return services.GetService<INeuronProxies>() is { } proxies ? proxies.Get<T>(id) : null; }
        catch (Exception error) when (error is InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            WarnOptionalNeuronUnavailable(logger, error, type);
            return null;
        }
    }

    public async Task SeedResonanceAsync(string scope, string experienceId, ExperienceBundle bundle, IResonanceField? explicitResonance, CancellationToken ct)
    {
        var resonance = explicitResonance ?? Resolve<IResonanceField>(scope, "ai.resonance", IResonanceField.DefaultKey);
        if (resonance is null) { return; }
        try
        {
            if (bundle.Expertise is not null)
            {
                _ = await resonance.ImportExperienceExpertise(bundle.Expertise, $"experience:{experienceId}", ct).WaitAsync(ct).ConfigureAwait(true);
            }
            await ObserveOwnerRulesAsync(resonance, experienceId, bundle.OwnerRules, ct).ConfigureAwait(true);
            if (bundle.Scripts is { Length: > 0 }) { _ = await resonance.SyncMountedSkills(ct).WaitAsync(ct).ConfigureAwait(true); }
        }
        catch (Exception error) when (error is not OperationCanceledException) { WarnResonanceSeed(logger, error); }
    }

    public async Task InhibitResonanceAsync(string scope, string experienceId, IReadOnlyCollection<string> scriptIds, IResonanceField? explicitResonance, CancellationToken ct)
    {
        var resonance = explicitResonance ?? Resolve<IResonanceField>(scope, "ai.resonance", IResonanceField.DefaultKey);
        if (resonance is null) { return; }
        try
        {
            var slug = NormalizeSlug(experienceId);
            var knots = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= 8; i++) { knots.Add($"zettel:exp-{slug}-rule-{i}"); }
            foreach (var scriptId in scriptIds) { if (!string.IsNullOrWhiteSpace(scriptId)) { knots.Add($"skill:{scriptId.Trim()}"); } }
            if (knots.Count > 0)
            {
                _ = await resonance.Inhibit(new($"experience:uninstall:{slug}", [.. knots], -1.0f, $"Experience '{experienceId}' uninstalled."), ct).WaitAsync(ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException) { WarnResonanceInhibit(logger, error); }
    }

    private static async Task ObserveOwnerRulesAsync(IResonanceField resonance, string experienceId, ExperienceOwnerRule[]? ownerRules, CancellationToken ct)
    {
        if (ownerRules is not { Length: > 0 }) { return; }
        var slug = NormalizeSlug(experienceId);
        var idx = 0;
        foreach (var rule in ownerRules)
        {
            if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText)) { continue; }
            idx++;
            _ = await resonance.Observe(new KnotObservation($"zettel:exp-{slug}-rule-{idx}", KnotModality.StablePattern, null,
                $"experience:{experienceId}", [], null, 1.15f, $"{rule.Subject.Trim()}: {rule.RuleText.Trim()}"), ct).WaitAsync(ct).ConfigureAwait(true);
        }
    }

    private static IApp AppIn(INeuronProxies proxies, string scope, string name)
        => proxies.Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(scope), name).Neuron);

    private static string NormalizeSlug(string experienceId)
    {
        var sb = new System.Text.StringBuilder(experienceId.Length);
        foreach (var ch in experienceId.Trim().ToLowerInvariant()) { sb.Append(char.IsLetterOrDigit(ch) ? ch : '-'); }
        return sb.ToString().Trim('-');
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional runtime port unavailable while projecting {Port}.")]
    private static partial void WarnOptionalNeuronUnavailable(ILogger logger, Exception error, string port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience install.")]
    private static partial void WarnResonanceSeed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience uninstall.")]
    private static partial void WarnResonanceInhibit(ILogger logger, Exception exception);
}
