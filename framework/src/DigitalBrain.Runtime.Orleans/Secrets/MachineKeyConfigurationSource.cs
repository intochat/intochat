using DigitalBrain.Identity.Local.Custody;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>
/// Supplies the master key (<see cref="RuntimeOptions.MasterKeyKey"/>) from <c>&lt;Home&gt;/secrets/master.key</c> when no explicit value exists,
/// through <see cref="MachineKeyFile"/>: it mints a 32-byte key (base64) on first start and refuses to mint while <c>&lt;Home&gt;/state</c> holds data.
/// </summary>
public sealed class MachineKeyConfigurationSource : IConfigurationSource
{
    /// <summary>The key file name under <c>&lt;Home&gt;/secrets</c>.</summary>
    public const string FileName = MachineKeyFile.FileName;

    /// <summary>Creates a source.</summary>
    /// <param name="home">Where the key and state live.</param>
    /// <param name="existing">The configuration built so far; an explicit master key there wins.</param>
    /// <param name="protector">null uses <see cref="MachineKeyProtectors.ForCurrentPlatform"/>.</param>
    /// <param name="options">Names the master key; null means <see cref="RuntimeOptions.Default"/>.</param>
    public MachineKeyConfigurationSource(StateHome home, IConfiguration? existing, IMachineKeyProtector? protector = null, RuntimeOptions? options = null)
    {
        Options = options ?? RuntimeOptions.Default;
        Home = home ?? throw new ArgumentNullException(nameof(home));
        Existing = existing;
        Protector = protector ?? MachineKeyProtectors.ForCurrentPlatform();
    }

    /// <summary>The key names.</summary>
    public RuntimeOptions Options { get; }

    /// <summary>The Home.</summary>
    public StateHome Home { get; }

    /// <summary>The configuration built so far.</summary>
    public IConfiguration? Existing { get; }

    /// <summary>The protector.</summary>
    public IMachineKeyProtector Protector { get; }

    /// <summary>The key file.</summary>
    public string KeyFile => Home.IsInMemory ? string.Empty : Path.Combine(Home.Secrets, FileName);

    /// <inheritdoc />
    public IConfigurationProvider Build(IConfigurationBuilder builder) => new KeySource(this);

    /// <summary>Reads the key, minting it when none exists (<see cref="MachineKeyFile.LoadOrMint"/>); null when an explicit key is configured.</summary>
    /// <exception cref="InvalidOperationException">The key file is missing while state holds data.</exception>
    public string? ResolveKey()
    {
        if (!string.IsNullOrWhiteSpace(Existing?[Options.MasterKeyKey])) { return null; }
        if (Home.IsInMemory)
        {
            return Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(MachineKeyFile.KeyLength));
        }
        try
        {
            return MachineKeyFile.LoadOrMint(KeyFile, Home.State, Protector, () => Home.EnsureCreated());
        }
        catch (InvalidOperationException missing)
        {
            throw new InvalidOperationException($"{Options.MasterKeyKey}: {missing.Message}", missing);
        }
    }

    private sealed class KeySource(MachineKeyConfigurationSource source) : ConfigurationProvider
    {
        public override void Load()
        {
            var key = source.ResolveKey();
            var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (key is not null) { data[source.Options.MasterKeyKey] = key; }
            Data = data;
        }
    }
}
