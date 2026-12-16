using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Skills;

/// <summary>
/// Canonical catalog of the 5 first-party trained <c>.intochatskill</c> GI mini-graphs (#1051),
/// wired into DI via <see cref="Register"/> in <c>ShippedShellAppsModule</c>.
/// </summary>
public static class ShippedSkillCatalog
{
    private static readonly Lazy<IReadOnlyList<SkillBundle>> AllCached = new(static () =>
    [
        CodebaseGuardianSkill.Bundle,
        SeniorCSharpDddArchitectSkill.Bundle,
        SmartRemoveBackgroundSkill.Bundle,
        MeetingZettelkastenSkill.Bundle,
        SalesIcpQualifierSkill.Bundle,
    ]);

    public static IReadOnlyList<SkillBundle> All => AllCached.Value;

    public static SkillBundle? FindById(string skillId)
        => string.IsNullOrWhiteSpace(skillId)
            ? null
            : All.FirstOrDefault(b => string.Equals(b.Manifest.SkillId, skillId.Trim(), StringComparison.OrdinalIgnoreCase));

    public static void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        foreach (var bundle in All)
        {
            services.AddSingleton(new ShippedSkillRegistration(bundle));
        }
    }
}
