using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Software;

/// <summary>
/// AOT-safe software options contract supporting dual Cloud/local configuration binding:
/// legacy <c>IntoChatOS:Modules:&lt;legacyKey&gt;:Options</c> is bound first and primary
/// <c>IntoChatOS:Software:&lt;owner&gt;:&lt;name&gt;</c> (or <see cref="OptionsSection"/>) is bound second
/// so primary always overrides legacy.
/// </summary>
public interface ISoftware<TOptions, TValidator> : ISoftware
    where TOptions : class, new()
    where TValidator : class, IValidateOptions<TOptions>
{
    static virtual string? OptionsSection => null;

    static virtual string? LegacyModuleKey => null;

    static abstract void BindOptions(TOptions options, IConfigurationSection section);
}

public static class SoftwareHostExtensions
{
    public static IServiceCollection AddSoftware<TSoftware, TOptions, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TValidator>(
        this IServiceCollection services,
        IConfiguration configuration)
        where TSoftware : ISoftware<TOptions, TValidator>
        where TOptions : class, new()
        where TValidator : class, IValidateOptions<TOptions>
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var descriptor = TSoftware.Descriptor;
        var manifest = descriptor.ToManifest();
        var id = manifest.Id;

        var primaryPath = TSoftware.OptionsSection ?? $"IntoChatOS:Software:{id.Owner}:{id.Name}";
        var legacyKey = TSoftware.LegacyModuleKey ?? id.Name;
        var legacyPath = $"IntoChatOS:Modules:{legacyKey}:Options";

        var primarySection = configuration.GetSection(primaryPath);
        var legacySection = configuration.GetSection(legacyPath);

        services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
        services.AddOptions<TOptions>()
            .Configure(opts =>
            {
                if (legacySection.Exists())
                {
                    TSoftware.BindOptions(opts, legacySection);
                }

                if (primarySection.Exists())
                {
                    TSoftware.BindOptions(opts, primarySection);
                }
            })
            .ValidateOnStart();

        services.AddSingleton(manifest);
        return services.AddSoftware<TSoftware>(configuration);
    }
}
