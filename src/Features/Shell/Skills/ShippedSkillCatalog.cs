using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Skills;

public static class ShippedSkillCatalog
{
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void RegisterSkillCliResolver()
#pragma warning restore CA2255
    {
        SkillCliBootstrap.ShippedSkillResolver ??= static id =>
            FindById(id) ?? All.FirstOrDefault(b => b.Manifest.SkillId.EndsWith("/" + id.Trim(), StringComparison.OrdinalIgnoreCase));
    }
    private static readonly Lazy<IReadOnlyList<SkillBundle>> MicroModelsCached = new(static () => LoadSafe(
        static () => CodebaseGuardianSkill.Bundle,
        static () => SeniorCSharpDddArchitectSkill.Bundle,
        static () => SmartRemoveBackgroundSkill.Bundle,
        static () => MeetingZettelkastenSkill.Bundle,
        static () => SalesIcpQualifierSkill.Bundle));

    private static readonly Lazy<IReadOnlyList<SkillBundle>> CapabilityPacksCached = new(static () => LoadSafe(
        static () => SwarmOrchestratorSkill.Bundle,
        static () => SelfHostingFactorySkill.Bundle,
        static () => LottieCreatorSkill.Bundle,
        static () => MissionPlannerSkill.Bundle,
        static () => DisciplinedExecutorSkill.Bundle,
        static () => RuntimeSentinelSkill.Bundle));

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
