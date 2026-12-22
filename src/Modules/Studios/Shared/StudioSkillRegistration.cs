using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Features.Studios.Shared;

internal static class StudioSkillRegistration
{
    public static void Register(IServiceCollection services, SkillBundle bundle)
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
