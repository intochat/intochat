using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Diagnostics;
using IntoChat.Software.Marketplace.Contracts.Treg;
using IntoChat.Software.Marketplace.Runtime.Workspace.Agents;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class ShippedSkillCatalog
{
    static ShippedSkillCatalog() => EnsureSkillCliResolverRegistered();

    public static void EnsureSkillCliResolverRegistered()
    {
        SkillCliBootstrap.ShippedSkillResolver ??= static id =>
            FindById(id) ?? All.FirstOrDefault(b => b.Manifest.SkillId.EndsWith("/" + id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static readonly Lazy<IReadOnlyList<SoftwareSkillPackage>> SeedBundlesCached = new(LoadSignedSeedBundles);

    private static readonly Lazy<IReadOnlyList<SoftwareSkillPackage>> MicroModelsCached = new(static () => MergeBundles(
        SeedBundlesCached.Value.Where(static b => b.CompiledHeads.Length > 0),
        LoadSafe(
            static () => CodebaseGuardianSkill.Bundle,
            static () => SeniorCSharpDddArchitectSkill.Bundle,
            static () => MeetingZettelkastenSkill.Bundle,
            static () => SalesIcpQualifierSkill.Bundle)));

    private static readonly Lazy<IReadOnlyList<SoftwareSkillPackage>> CapabilityPacksCached = new(static () => MergeBundles(
        SeedBundlesCached.Value.Where(static b => b.CompiledHeads.Length == 0),
        LoadSafe(
            static () => LottieCreatorSkill.Bundle)));

    private static IReadOnlyList<SoftwareSkillPackage> LoadSignedSeedBundles()
    {
        var skillsRoot = LocateSkillsRoot();
        if (skillsRoot is null)
        {
            return [];
        }

        var loaded = new List<SoftwareSkillPackage>();
        foreach (var seedFile in Directory.EnumerateFiles(skillsRoot, "*.skillbundle.json", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            TryAddVerifiedSeed(seedFile, loaded);
        }

        AddUnseededDirectoryBundles(skillsRoot, loaded);
        return loaded;
    }

    private static void TryAddVerifiedSeed(string seedFile, List<SoftwareSkillPackage> loaded)
    {
        try
        {
            var json = File.ReadAllText(seedFile);
            var bundle = JsonSerializer.Deserialize(json, MarketplaceContractsJson.Default.SoftwareSkillPackage);
            if (bundle?.Manifest is not null && SkillBundleSigning.VerifyBundleSignature(bundle, out _))
            {
                loaded.Add(bundle);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            System.Diagnostics.Trace.TraceWarning($"[ShippedSkillCatalog] Skipping invalid seed '{seedFile}': {ex.Message}");
        }
    }

    private static void AddUnseededDirectoryBundles(string skillsRoot, List<SoftwareSkillPackage> loaded)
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
                System.Diagnostics.Trace.TraceWarning($"[ShippedSkillCatalog] Skipping skill directory '{dir}': {ex.Message}");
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

    private static IReadOnlyList<SoftwareSkillPackage> MergeBundles(IEnumerable<SoftwareSkillPackage> primary, IEnumerable<SoftwareSkillPackage> fallback)
    {
        var byId = new Dictionary<string, SoftwareSkillPackage>(StringComparer.OrdinalIgnoreCase);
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

    private static IReadOnlyList<SoftwareSkillPackage> LoadSafe(params Func<SoftwareSkillPackage>[] factories)
    {
        var loaded = new List<SoftwareSkillPackage>(factories.Length);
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
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
            {
                System.Diagnostics.Trace.TraceWarning($"[ShippedSkillCatalog] Skipping failed shipped skill bundle: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return loaded;
    }

    private static readonly Lazy<IReadOnlyList<SoftwareSkillPackage>> AllCached = new(static () =>
    [
        .. MicroModelsCached.Value,
        .. CapabilityPacksCached.Value,
    ]);

    public static IReadOnlyList<SoftwareSkillPackage> MicroModels => MicroModelsCached.Value;

    public static IReadOnlyList<SoftwareSkillPackage> CapabilityPacks => CapabilityPacksCached.Value;

    public static IReadOnlyList<SoftwareSkillPackage> All => AllCached.Value;

    public static SoftwareSkillPackage? FindById(string skillId)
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

    public static void RegisterSkill(IServiceCollection services, SoftwareSkillPackage bundle)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(bundle);
        var skillId = SkillSigningAndWeightCodec.NormalizeSkillId(bundle.Manifest.SkillId);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        var exists = services.Any(d =>
            d.ServiceType == typeof(BuiltInSkillRegistration)
            && d.ImplementationInstance is BuiltInSkillRegistration existing
            && string.Equals(SkillSigningAndWeightCodec.NormalizeSkillId(existing.Bundle.Manifest.SkillId), skillId, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            services.AddSingleton(new BuiltInSkillRegistration(bundle));
        }
    }
}