using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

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
            resource.WithEnvironment(SoftwareConfiguration.EnvironmentName(IdentityHostOptions.Key(name)), value);
        }
    }
}
