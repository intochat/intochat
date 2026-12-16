using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Lightweight, zero-silo CLI dispatcher for <c>IntoChat.OS.Kernel --custody-wrap wrap|unwrap</c>
/// (<c>PIN_VAULT_WRAP</c> outer layer) and <c>--pin-receiver &lt;entryName&gt;</c>.
/// Constructs only <see cref="IConfiguration"/> + <see cref="HostCustodyHosting.AddHostMasterKeyCustody"/>
/// without booting ASP.NET or Orleans.
/// </summary>
public static class PinVaultCliLauncher
{
    public const string CustodyWrapFlag = "--custody-wrap";
    public const string PinReceiverFlag = "--pin-receiver";

    public static async Task<int> RunCustodyWrapAsync(
        string[] args,
        Stream stdin,
        Stream stdout,
        IConfiguration? config,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(stdout);

        var command = ExtractSubcommand(args, CustodyWrapFlag);
        if (command is not ("wrap" or "unwrap"))
        {
            return 64; // EX_USAGE
        }

        var effectiveConfig = config ?? new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton(effectiveConfig);
        services.AddHostMasterKeyCustody(effectiveConfig);

        await using var provider = services.BuildServiceProvider();
        var custody = ResolveCustody(provider, effectiveConfig);
        if (custody is null)
        {
            return 69; // EX_UNAVAILABLE
        }

        var wrapper = new CustodyEnvelopeWrapper(custody);
        try
        {
            if (string.Equals(command, "wrap", StringComparison.Ordinal))
            {
                await wrapper.WrapStreamAsync(stdin, stdout, ct).ConfigureAwait(false);
            }
            else
            {
                await wrapper.UnwrapStreamAsync(stdin, stdout, ct).ConfigureAwait(false);
            }

            return 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception ex) when (ex is CryptographicException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            // Never echo stdin/stdout payload bytes on failure.
            return 77;
        }
    }

    public static async Task<int> RunPinReceiverAsync(
        string[] args,
        Stream stdin,
        IConfiguration? config,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdin);

        var entryName = ExtractSubcommand(args, PinReceiverFlag);
        if (!PinVaultEntryName.IsValid(entryName))
        {
            return 64;
        }

        var effectiveConfig = config ?? new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .Build();
        var home = SovereignHome.Resolve(effectiveConfig);
        var endpoint = PinVaultReceiverEndpoint.Resolve(effectiveConfig, home);

        try
        {
            await PinVaultReceiverClient.SendFromStreamAsync(entryName!, stdin, endpoint, ct).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    private static string? ExtractSubcommand(string[] args, string flag)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (string.Equals(args[0], flag, StringComparison.Ordinal))
        {
            return args.Length == 2 ? args[1] : null;
        }

        return args.Length == 1 ? args[0] : null;
    }

    private static IMasterKeyCustody? ResolveCustody(IServiceProvider provider, IConfiguration config)
    {
        if (provider.GetService<IMasterKeyCustody>() is { } registered)
        {
            return registered;
        }

        var topology = config[IntoChatOSNames.TopologyKey];
        if (IntoChatOSNames.IsSovereignTopology(topology))
        {
            // Sovereign topology requires explicit hardware custody (TPM2 / PortableFido2 / EphemeralRam).
            return null;
        }

        var masterKey = config[IntoChatOSNames.MasterKeyConfigurationKey]
            ?? Environment.GetEnvironmentVariable(IntoChatOSNames.MasterKeyEnvironmentVariable);
        return string.IsNullOrWhiteSpace(masterKey)
            ? null
            : new ConfiguredMasterKeyCustody(Encoding.UTF8.GetBytes(masterKey));
    }
}
