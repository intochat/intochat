using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

internal static class HttpIdentityProjection
{
    public static IdentityHostOptions FromConfiguration(IConfiguration configuration)
    {
        var identity = configuration.GetSection(IdentityHostOptions.SectionName).Get<IdentityHostOptions>() ?? new();
        if (!identity.Validate())
        {
            throw new InvalidOperationException($"{IdentityHostOptions.SectionName} must name a cookie, protection application, protection container and session claims.");
        }

        return identity;
    }

    public static void Apply<T>(this IdentityHostOptions identity, IResourceBuilder<T> resource)
        where T : IResourceWithEnvironment
    {
        foreach (var (name, value) in new[]
        {
            (nameof(IdentityHostOptions.CookieName), identity.CookieName),
            (nameof(IdentityHostOptions.ProtectionApplicationName), identity.ProtectionApplicationName),
            (nameof(IdentityHostOptions.ProtectionContainerName), identity.ProtectionContainerName),
        })
        {
            resource.WithEnvironment(ModuleConfiguration.EnvironmentName(IdentityHostOptions.Key(name)), value);
        }
    }
}
