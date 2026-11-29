using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Identity.Local.Tests.Unit;

// Golden bytes written by the code before OS-28 (one AEAD primitive, vault v2): custody and master-key envelopes must open
// byte-for-byte as they did, vault v1 records must still open, and only an owner's write re-seals v1 as v2.
public sealed class VaultFormatFacts
{
    private const string Root = "b53Xq3MQfSy+AcZpSuiNWWF2bkED+/uNRz2FlQ0PyX8="; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string CustodySecret = "7m2PywP3RuZbnIo9C4UlCP/R5tgQyDkxfrfu8M5c7M8N9XbY1vIygcI="; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string OwnerKey = "uJGKuRryVGci0SfeUT2VEnCSTm4NNAo2NBrplH4HM18="; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string WrappedOwnerKey = "mk4:7j/V0qoU9lNe6Sg385WsALvCchh2FhyXc5QT+qn43LF+6pu3M0kqqwzxFKPKFT7ZzLphP8rKkAsG29Z0"; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string ConfiguredMk4 = "mk4:znFXUm+zWQG1cTQdGpVlawsS0ZTN3NLU5bicZWpcieLvmciYYodK8+rIL8OxbW6xpMdmcKkpyf5BWYsi"; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string VaultV1Secret = "hGmU1Fh5M0lRmzQyLYMPrZkzD5jzDq5etuS0UwonUaD4lT9zbx0+Gfpk/Q=="; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string VaultV1Other = "sCRrNlv6sVZW1fc8mvOm1WXkoF+LW8sSkVVT97/K3sRwYTWEqWu89D3S"; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string ConnectionKeyId = "mk4:EQKpY9/dgvNYe/cyy38KiOjTlxb3+J/xB5x3PHaUQaNC3RaVkd8o6d5doO9ag7Aybdbhm91jxvSO+tPO"; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string ConnectionCipher = "Lqw+hhDdsCoiGx5CxXFe3N/b0mOealbMxSiQOeaiomsfDG8BYyTQLHAJ6cNiFIU="; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string BrainKeyId = "brain2:fybNtM8syGBrc1S2GdmYV4fA7ipzX+2+/NwBW5qxcIdVT1uILg6nBq3UW4bgZFjnraptIcEodW1aN+mt"; // gitleaks:allow (pre-OS-28 golden test fixture)
    private const string BrainCipher = "5YlxamGeLFffYCVIE/NxpKWsqE4gN6ufdNubt890KUCFTYc0SfMtczE0"; // gitleaks:allow (pre-OS-28 golden test fixture)

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);
    private static readonly NeuronId Alice = new(new BrainId("system"), IVault.Type, "alice");

    [Fact]
    public void Custody_and_owner_key_envelopes_written_before_still_open()
    {
        using var home = GoldenHome();
        var custody = new FileMasterKeyCustody(home.Path);
        Assert.Equal("golden-secret", Encoding.UTF8.GetString(custody.Unwrap("local", "golden-context", Convert.FromBase64String(CustodySecret))));
        Assert.Equal(Convert.FromBase64String(OwnerKey), new MasterKeyWrapper(custody).Unwrap(WrappedOwnerKey));
        Assert.Equal(Convert.FromBase64String(OwnerKey), new MasterKeyWrapper(Encoding.UTF8.GetBytes("golden-configured-master-key")).Unwrap(ConfiguredMk4));
    }

    [Fact]
    public void Custody_still_writes_the_unversioned_frame()
    {
        using var home = GoldenHome();
        var wrapped = new FileMasterKeyCustody(home.Path).Wrap("local", "golden-context", [1, 2, 3]);
        Assert.Equal(12 + 3 + 16, wrapped.Length);
        Assert.Equal([1, 2, 3], new FileMasterKeyCustody(home.Path).Unwrap("local", "golden-context", wrapped));
    }

    [Fact]
    public async Task Sealer_secrets_written_before_still_open()
    {
        using var home = GoldenHome();
        var sealer = new LocalSecretSealer(new FileMasterKeyCustody(home.Path));
        Assert.Equal("connection-v1-value", sealer.Open(new SealedSecret { KeyId = ConnectionKeyId, Cipher = ConnectionCipher }));
        Assert.Equal("brain-v1-value", await sealer.Open("brain-1", new SealedSecret { KeyId = BrainKeyId, Cipher = BrainCipher }));
    }

    [Fact]
    public async Task Sealer_writes_v2_bound_to_its_brain()
    {
        using var home = GoldenHome();
        var sealer = new LocalSecretSealer(new FileMasterKeyCustody(home.Path));
        var plain = sealer.Seal("github-token", "connection-v2-value");
        Assert.Equal(Aead.Version, Convert.FromBase64String(plain.Cipher)[0]);
        Assert.Equal("connection-v2-value", sealer.Open(plain));
        var brain = await sealer.Seal("brain-1", "signing", "brain-v2-value");
        Assert.Equal(Aead.Version, Convert.FromBase64String(brain.Cipher)[0]);
        Assert.Equal("brain-v2-value", await sealer.Open("brain-1", brain));
    }

    [Fact]
    public void A_v1_vault_record_opens_and_says_it_is_legacy()
    {
        var key = Convert.FromBase64String(OwnerKey);
        Assert.Equal("s3cret-v1-value", SecretCipher.Open(key, "vault/alice/pat", VaultV1Secret, out var legacy));
        Assert.True(legacy);
        var v2 = SecretCipher.Seal(key, "vault/alice/pat", "s3cret-v2-value");
        Assert.Equal("s3cret-v2-value", SecretCipher.Open(key, "vault/alice/pat", v2, out legacy));
        Assert.False(legacy);
    }

    [Fact]
    public async Task A_vault_written_before_resolves_without_being_rewritten()
    {
        using var home = GoldenHome();
        await using var os = Os(home);
        os.SeedStoredState(Alice, V1State());
        var vault = os.Get<IVault>(Alice);

        using (os.Edge.EnterKernel(new BrainId("system")))
        {
            Assert.Equal(["other-v1-value", "s3cret-v1-value"], (await vault.Values()).Order(StringComparer.Ordinal));
        }

        using (os.Edge.Enter(os.Edge.App("assistant", new Actor.Person("alice", "acc-1"), new BrainId("system"))))
        {
            Assert.Equal("s3cret-v1-value", await vault.Resolve(new SecretRef { Reference = "secret://alice/pat" }));
        }

        var stored = os.Journal(Alice.Brain).Load<VaultState>(Alice)!;
        Assert.Equal(VaultV1Secret, stored.Fields["pat"].SealedSecret);
        Assert.Equal(VaultV1Other, stored.Fields["other"].SealedSecret);
    }

    [Fact]
    public async Task The_owners_next_write_reseals_the_vaults_v1_records_as_v2()
    {
        using var home = GoldenHome();
        await using var os = Os(home);
        os.SeedStoredState(Alice, V1State());
        var vault = os.Get<IVault>(Alice);

        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", new BrainId("system"))))
        {
            await vault.Set("new", "New", "new-v2-value");
        }

        var stored = os.Journal(Alice.Brain).Load<VaultState>(Alice)!;
        Assert.Equal(WrappedOwnerKey, stored.WrappedOwnerKey);
        var key = Convert.FromBase64String(OwnerKey);
        foreach (var (name, expected) in new[] { ("pat", "s3cret-v1-value"), ("other", "other-v1-value"), ("new", "new-v2-value") })
        {
            Assert.Equal(Aead.Version, Convert.FromBase64String(stored.Fields[name].SealedSecret)[0]);
            Assert.Equal(expected, SecretCipher.Open(key, $"vault/alice/{name}", stored.Fields[name].SealedSecret, out var legacy));
            Assert.False(legacy);
        }

        Assert.Equal("PAT", stored.Fields["pat"].Label);
        using (os.Edge.EnterKernel(new BrainId("system")))
        {
            Assert.Equal(["new-v2-value", "other-v1-value", "s3cret-v1-value"], (await vault.Values()).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task A_v2_ciphertext_swapped_into_another_field_fails_authentication()
    {
        using var home = GoldenHome();
        await using var os = Os(home);
        var vault = os.Get<IVault>(Alice);
        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", new BrainId("system"))))
        {
            await vault.Set("github-token", "GitHub", "github-value");
            await vault.Set("openai-key", "OpenAI", "openai-value");
        }

        var stored = os.Journal(Alice.Brain).Load<VaultState>(Alice)!;
        var key = new MasterKeyWrapper(new FileMasterKeyCustody(home.Path)).Unwrap(stored.WrappedOwnerKey);
        Assert.ThrowsAny<CryptographicException>(() => SecretCipher.Open(key, "vault/alice/github-token", stored.Fields["openai-key"].SealedSecret));
        Assert.ThrowsAny<CryptographicException>(() => SecretCipher.Open(key, "vault/bob/openai-key", stored.Fields["openai-key"].SealedSecret));
        Assert.Equal("openai-value", SecretCipher.Open(key, "vault/alice/openai-key", stored.Fields["openai-key"].SealedSecret));

        // A storage-level swap of the two fields' ciphertexts: the vault refuses both instead of returning the other secret.
        var github = stored.Fields["github-token"].SealedSecret;
        stored.Fields["github-token"].SealedSecret = stored.Fields["openai-key"].SealedSecret;
        stored.Fields["openai-key"].SealedSecret = github;
        await using var swapped = Os(home);
        swapped.SeedStoredState(Alice, System.Text.Json.JsonSerializer.Serialize(stored, Web));
        using (swapped.Edge.Enter(swapped.Edge.App("assistant", new Actor.Person("alice", "acc-1"), new BrainId("system"))))
        {
            await Assert.ThrowsAnyAsync<CryptographicException>(() => swapped.Get<IVault>(Alice).Resolve(new SecretRef { Reference = "secret://alice/github-token" }));
            await Assert.ThrowsAnyAsync<CryptographicException>(() => swapped.Get<IVault>(Alice).Resolve(new SecretRef { Reference = "secret://alice/openai-key" }));
        }
    }

    private static TestOS Os(TempDirectory home)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IMasterKeyCustody>(new FileMasterKeyCustody(home.Path));
        var os = TestOS.Local(options => options.Services = services.BuildServiceProvider());
        os.Register<VaultNeuron>();
        return os;
    }

    private static TempDirectory GoldenHome()
    {
        var home = new TempDirectory("db-vault-golden-");
        File.WriteAllBytes(Path.Combine(home.Path, "master-key"), Convert.FromBase64String(Root));
        return home;
    }

    private static string V1State() => $$$"""
        {"owner":"alice","wrappedOwnerKey":"{{{WrappedOwnerKey}}}","fields":{
          "pat":{"fieldPath":"pat","kind":1,"isSecret":true,"label":"PAT","isSet":true,"sealedValue":"","sealedSecret":"{{{VaultV1Secret}}}"},
          "other":{"fieldPath":"other","kind":1,"isSecret":true,"label":"Other","isSet":true,"sealedValue":"","sealedSecret":"{{{VaultV1Other}}}"}
        }}
        """;
}
