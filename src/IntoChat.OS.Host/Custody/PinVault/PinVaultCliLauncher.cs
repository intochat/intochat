using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Custody.PinVault;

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
        if (command is not ("wrap" or "unwrap")) { return 64; }

        var effectiveConfig = config ?? new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var services = new ServiceCollection();
        services.AddSingleton(effectiveConfig);
        services.AddHostMasterKeyCustody(effectiveConfig);

        await using var provider = services.BuildServiceProvider();
        var custody = ResolveCustody(provider, effectiveConfig);
        return custody is null
            ? 69
            : await ExecuteCustodyWrapAsync(new CustodyEnvelopeWrapper(custody), command, stdin, stdout, ct).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteCustodyWrapAsync(
        CustodyEnvelopeWrapper wrapper,
        string command,
        Stream stdin,
        Stream stdout,
        CancellationToken ct)
    {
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
        if (!PinVaultEntryName.IsValid(entryName)) { return 64; }

        var effectiveConfig = config ?? new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var endpoint = PinVaultReceiverEndpoint.Resolve(effectiveConfig, SovereignHome.Resolve(effectiveConfig));
        try
        {
            await PinVaultReceiverClient.SendFromStreamAsync(entryName!, stdin, endpoint, ct).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 130; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { return 1; }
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

        if (IntoChatOSNames.IsSovereignTopology(config[IntoChatOSNames.TopologyKey]))
        {
            return null;
        }

        var masterKey = config[IntoChatOSNames.MasterKeyConfigurationKey]
            ?? Environment.GetEnvironmentVariable(IntoChatOSNames.MasterKeyEnvironmentVariable);
        return string.IsNullOrWhiteSpace(masterKey)
            ? null
            : new ConfiguredMasterKeyCustody(Encoding.UTF8.GetBytes(masterKey));
    }
}
