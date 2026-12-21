using System.Diagnostics;
using System.Text.Json;
using IntoChat.OS.Modules.Apps;
using IntoChat.Treg;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Skills;

public static class ShippedSkillCatalog
{
    static ShippedSkillCatalog() => EnsureSkillCliResolverRegistered();

    public static void EnsureSkillCliResolverRegistered()
    {
        SkillCliBootstrap.ShippedSkillResolver ??= static id =>
            FindById(id) ?? All.FirstOrDefault(b => b.Manifest.SkillId.EndsWith("/" + id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static readonly Lazy<IReadOnlyList<SkillBundle>> SeedBundlesCached = new(LoadSignedSeedBundles);

    private static readonly Lazy<IReadOnlyList<SkillBundle>> MicroModelsCached = new(static () => MergeBundles(
        SeedBundlesCached.Value.Where(static b => b.CompiledHeads.Length > 0),
        LoadSafe(
            static () => CodebaseGuardianSkill.Bundle,
            static () => SeniorCSharpDddArchitectSkill.Bundle,
            static () => MeetingZettelkastenSkill.Bundle,
            static () => SalesIcpQualifierSkill.Bundle)));

    private static readonly Lazy<IReadOnlyList<SkillBundle>> CapabilityPacksCached = new(static () => MergeBundles(
        SeedBundlesCached.Value.Where(static b => b.CompiledHeads.Length == 0),
        LoadSafe(
            static () => SwarmOrchestratorSkill.Bundle,
            static () => SelfHostingFactorySkill.Bundle,
            static () => LottieCreatorSkill.Bundle,
            static () => MissionPlannerSkill.Bundle,
            static () => DisciplinedExecutorSkill.Bundle,
            static () => RuntimeSentinelSkill.Bundle)));

    private static IReadOnlyList<SkillBundle> LoadSignedSeedBundles()
    {
        var skillsRoot = LocateSkillsRoot();
        if (skillsRoot is null)
        {
            return [];
        }

        var loaded = new List<SkillBundle>();
        foreach (var seedFile in Directory.EnumerateFiles(skillsRoot, "*.skillbundle.json", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            TryAddVerifiedSeed(seedFile, loaded);
        }

        AddUnseededDirectoryBundles(skillsRoot, loaded);
        return loaded;
    }

    private static void TryAddVerifiedSeed(string seedFile, List<SkillBundle> loaded)
    {
        try
        {
            var json = File.ReadAllText(seedFile);
            var bundle = JsonSerializer.Deserialize(json, MarketplaceContractsJson.Default.SkillBundle);
            if (bundle?.Manifest is not null && SkillBundleSigning.VerifyBundleSignature(bundle, out _))
            {
                loaded.Add(bundle);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            Trace.TraceWarning($"[ShippedSkillCatalog] Skipping invalid seed '{seedFile}': {ex.Message}");
        }
    }

    private static void AddUnseededDirectoryBundles(string skillsRoot, List<SkillBundle> loaded)
    {
        var seen = new HashSet<string>(loaded.Select(static b => SkillSigningAndWeightCodec.NormalizeSkillId(b.Manifest.SkillId)), StringComparer.OrdinalIgnoreCase);
        foreach (var manifestFile in Directory.EnumerateFiles(skillsRoot, "skill.json", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            var dir = Path.GetDirectoryName(manifestFile);
            if (string.IsNullOrWhiteSpace(dir)) { continue; }
            try
            {
                var bundle = SkillDirectoryPackager.PackDirectory(dir);
                var normId = SkillSigningAndWeightCodec.NormalizeSkillId(bundle.Manifest.SkillId);
                if (seen.Add(normId)) { loaded.Add(bundle); }
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
            {
                Trace.TraceWarning($"[ShippedSkillCatalog] Skipping skill directory '{dir}': {ex.Message}");
            }
        }
    }

    private static string? LocateSkillsRoot()
    {
        if (Environment.GetEnvironmentVariable("INTOCHAT_SKILLS_DIR") is { Length: > 0 } envDir && Directory.Exists(envDir))
        {
            return Path.GetFullPath(envDir);
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var candidate = Path.Combine(current.FullName, "skills");
                if (Directory.Exists(candidate)) { return candidate; }
                current = current.Parent;
            }
        }

        return null;
    }

    private static IReadOnlyList<SkillBundle> MergeBundles(IEnumerable<SkillBundle> primary, IEnumerable<SkillBundle> fallback)
    {
        var byId = new Dictionary<string, SkillBundle>(StringComparer.OrdinalIgnoreCase);
        foreach (var bundle in primary.Concat(fallback))
        {
            var id = SkillSigningAndWeightCodec.NormalizeSkillId(bundle.Manifest.SkillId);
            if (!string.IsNullOrWhiteSpace(id) && !byId.ContainsKey(id))
            {
                byId[id] = bundle;
            }
        }

        return [.. byId.Values];
    }

    private static IReadOnlyList<SkillBundle> LoadSafe(params Func<SkillBundle>[] factories)
    {
        var loaded = new List<SkillBundle>(factories.Length);
        foreach (var factory in factories)
        {
            try
            {
                var bundle = factory();
                if (bundle is not null)
                {
                    loaded.Add(bundle);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[ShippedSkillCatalog] Skipping failed shipped skill bundle: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return loaded;
    }

    private static readonly Lazy<IReadOnlyList<SkillBundle>> AllCached = new(static () =>
    [
        .. MicroModelsCached.Value,
        .. CapabilityPacksCached.Value,
    ]);

    public static IReadOnlyList<SkillBundle> MicroModels => MicroModelsCached.Value;

    public static IReadOnlyList<SkillBundle> CapabilityPacks => CapabilityPacksCached.Value;

    public static IReadOnlyList<SkillBundle> All => AllCached.Value;

    public static SkillBundle? FindById(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return null;
        }

        var canonical = SkillSigningAndWeightCodec.NormalizeSkillId(skillId);
        return All.FirstOrDefault(b => string.Equals(b.Manifest.SkillId, canonical, StringComparison.OrdinalIgnoreCase));
    }

    public static void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        EnsureSkillCliResolverRegistered();
        foreach (var bundle in All)
        {
            RegisterSkill(services, bundle);
        }
    }

    public static void RegisterSkill(IServiceCollection services, SkillBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(bundle);
        var skillId = SkillSigningAndWeightCodec.NormalizeSkillId(bundle.Manifest.SkillId);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        var exists = services.Any(d =>
            d.ServiceType == typeof(ShippedSkillRegistration)
            && d.ImplementationInstance is ShippedSkillRegistration existing
            && string.Equals(SkillSigningAndWeightCodec.NormalizeSkillId(existing.Bundle.Manifest.SkillId), skillId, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            services.AddSingleton(new ShippedSkillRegistration(bundle));
        }
    }
}
