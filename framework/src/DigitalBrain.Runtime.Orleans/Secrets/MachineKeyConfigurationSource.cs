using DigitalBrain.Identity.Local.Custody;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

public sealed class MachineKeyConfigurationSource : IConfigurationSource
{
    public const string FileName = MachineKeyFile.FileName;

    public MachineKeyConfigurationSource(StateHome home, IConfiguration? existing, IMachineKeyProtector? protector = null, RuntimeOptions? options = null)
    {
        Options = options ?? RuntimeOptions.Default;
        Home = home ?? throw new ArgumentNullException(nameof(home));
        Existing = existing;
        Protector = protector ?? MachineKeyProtectors.ForCurrentPlatform();
    }

    public RuntimeOptions Options { get; }

    public StateHome Home { get; }

    public IConfiguration? Existing { get; }

    public IMachineKeyProtector Protector { get; }

    public string KeyFile => Home.IsInMemory ? string.Empty : Path.Combine(Home.Secrets, FileName);

    public IConfigurationProvider Build(IConfigurationBuilder builder) => new KeySource(this);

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
