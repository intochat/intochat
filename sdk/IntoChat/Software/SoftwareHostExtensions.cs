using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Software;

/// <summary>
/// AOT-safe software options contract binding strictly to
/// <c>IntoChatOS:Software:&lt;owner&gt;:&lt;name&gt;</c> (or <see cref="OptionsSection"/>).
/// </summary>
public interface ISoftware<TOptions, TValidator> : ISoftware
    where TOptions : class, new()
    where TValidator : class, IValidateOptions<TOptions>
{
    static virtual string? OptionsSection => null;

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

        var sectionPath = TSoftware.OptionsSection ?? SoftwareConfiguration.Section(id);
        var section = configuration.GetSection(sectionPath);

        services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
        services.AddOptions<TOptions>()
            .Configure(opts =>
            {
                if (section.Exists())
                {
                    TSoftware.BindOptions(opts, section);
                }
            })
            .ValidateOnStart();

        services.AddSingleton(manifest);
        return services.AddSoftware<TSoftware>(configuration);
    }
}
