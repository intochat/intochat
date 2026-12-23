using System.Text;
using IntoChat.Host.Configuration;
using IntoChat.Host.Vault;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Host.Custody;

public sealed class MasterKeyOptions
{
    public const string SectionName = "IntoChatOS";
    public string MasterKey { get; set; } = "";
}

internal sealed class MasterKeyOptionsValidator(IConfiguration config) : IValidateOptions<MasterKeyOptions>
{
    public ValidateOptionsResult Validate(string? name, MasterKeyOptions options)
    {
        var topology = config[IntoChatOSNames.TopologyKey];
        if (IntoChatOSNames.IsSovereignTopology(topology) || IntoChatOSNames.UsesLocalModuleDefaults(topology))
        {
            return ValidateOptionsResult.Success;
        }

        var custodyRaw = config[IntoChatOSNames.CustodyConfigurationKey];
        if (!string.IsNullOrWhiteSpace(custodyRaw)
            && Enum.TryParse<MasterKeyCustodyKind>(custodyRaw, ignoreCase: true, out var kind)
            && kind != MasterKeyCustodyKind.Configured)
        {
            return ValidateOptionsResult.Success;
        }

        return string.IsNullOrWhiteSpace(options.MasterKey)
            ? ValidateOptionsResult.Fail(
                $"Configure {IntoChatOSNames.MasterKeyConfigurationKey} via the {IntoChatOSNames.MasterKeyEnvironmentVariable} environment secret before starting the host.")
            : ValidateOptionsResult.Success;
    }
}

public static class MasterKeyHosting
{
    public static IServiceCollection AddMasterKeyCustody(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptionsWithValidateOnStart<MasterKeyOptions, MasterKeyOptionsValidator>()
            .BindConfiguration(MasterKeyOptions.SectionName);
        services.TryAddSingleton<IMasterKeyCustody>(CreateConfiguredMasterKeyCustody);
        services.TryAddSingleton(static sp =>
        {
            var custody = sp.GetRequiredService<IMasterKeyCustody>();
            var master = sp.GetService<IOptions<MasterKeyOptions>>()?.Value.MasterKey;
            return string.IsNullOrWhiteSpace(master)
                ? new MasterKeyWrapper(custody)
                : new MasterKeyWrapper(custody, Encoding.UTF8.GetBytes(master));
        });
        return services;
    }

    private static IMasterKeyCustody CreateConfiguredMasterKeyCustody(IServiceProvider sp)
    {
        var config = sp.GetService<IConfiguration>();
        if (IntoChatOSNames.IsSovereignTopology(config?[IntoChatOSNames.TopologyKey]))
        {
            throw new InvalidOperationException(
                "Sovereign OS forbids plaintext file or env-configured master key custody; use TPM2, PortableFido2, EphemeralRam, or StrongBox.");
        }

        var master = sp.GetRequiredService<IOptions<MasterKeyOptions>>().Value.MasterKey;
        return string.IsNullOrWhiteSpace(master)
            ? throw new InvalidOperationException($"{IntoChatOSNames.MasterKeyConfigurationKey} is not configured.")
            : new ConfiguredMasterKeyCustody(Encoding.UTF8.GetBytes(master));
    }
}
