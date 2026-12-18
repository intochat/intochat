using IntoChat.CreativeStudio;
using IntoChat.OS.Apps.RemoveBackground;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.SoftwareEngineering;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Skills;

/// <summary>
/// Canonical catalog of the 5 first-party trained <c>.intochatskill</c> GI mini-graphs (#1051)
/// and the 3 shipped capability packs (<c>intochat/creative-studio</c>, <c>intochat/remove-background</c>,
/// <c>intochat/software-engineering</c>), wired into DI via <see cref="Register"/> in <c>ShippedShellAppsModule</c>.
/// </summary>
public static class ShippedSkillCatalog
{
    private static readonly Lazy<IReadOnlyList<SkillBundle>> MicroModelsCached = new(static () =>
    [
        CodebaseGuardianSkill.Bundle,
        SeniorCSharpDddArchitectSkill.Bundle,
        SmartRemoveBackgroundSkill.Bundle,
        MeetingZettelkastenSkill.Bundle,
        SalesIcpQualifierSkill.Bundle,
    ]);

    private static readonly Lazy<IReadOnlyList<SkillBundle>> CapabilityPacksCached = new(static () =>
    [
        CreativeStudioSkill.Bundle,
        RemoveBackgroundSkill.Bundle,
        SoftwareEngineeringSkill.Bundle,
        SwarmOrchestratorSkill.Bundle,
    ]);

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

        var canonical = SkillIdentityMigration.NormalizeId(skillId);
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
        var skillId = SkillIdentityMigration.NormalizeId(bundle.Manifest.SkillId);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        var exists = services.Any(d =>
            d.ServiceType == typeof(ShippedSkillRegistration)
            && d.ImplementationInstance is ShippedSkillRegistration existing
            && string.Equals(SkillIdentityMigration.NormalizeId(existing.Bundle.Manifest.SkillId), skillId, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            services.AddSingleton(new ShippedSkillRegistration(bundle));
        }
    }
}
