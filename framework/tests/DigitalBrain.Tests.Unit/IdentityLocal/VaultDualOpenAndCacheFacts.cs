using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;

namespace DigitalBrain.Identity.Local.Tests.Unit;

public sealed class VaultDualOpenAndCacheFacts
{
    internal static readonly byte[] TestMasterBytes = Encoding.UTF8.GetBytes("super-secret-master-key-for-os04-tests");

    [Fact]
    public void MasterKeyWrapper_emits_mk4_and_dual_opens_both_legacy_mk3_formats()
    {
        var ownerKey = SecretCipher.NewKey();
        var custody = new ConfiguredMasterKeyCustody(TestMasterBytes);
        var wrapper = new MasterKeyWrapper(custody, TestMasterBytes);
        var mk4 = wrapper.Wrap(ownerKey);
        Assert.StartsWith(MasterKeyWrapper.CurrentPrefix, mk4, StringComparison.Ordinal);
        Assert.Equal(ownerKey, wrapper.Unwrap(mk4));

        var legacyCustodyMk3 = MasterKeyWrapper.LegacyPrefix
            + Convert.ToBase64String(custody.Wrap("local", "DigitalBrain.OwnerKeys.v3", ownerKey));
        var legacyRawMk3 = BuildLegacyRawMk3(ownerKey);

        Assert.Equal(ownerKey, wrapper.Unwrap(legacyCustodyMk3));
        Assert.Equal(ownerKey, wrapper.Unwrap(legacyRawMk3));

        var rawWrapper = new MasterKeyWrapper(TestMasterBytes);
        var rawMk4 = rawWrapper.Wrap(ownerKey);
        Assert.StartsWith(MasterKeyWrapper.CurrentPrefix, rawMk4, StringComparison.Ordinal);
        Assert.Equal(ownerKey, rawWrapper.Unwrap(rawMk4));
        Assert.Equal(ownerKey, wrapper.Unwrap(rawMk4));
        Assert.Equal(ownerKey, rawWrapper.Unwrap(mk4));
        Assert.Equal(ownerKey, rawWrapper.Unwrap(legacyCustodyMk3));
        Assert.Equal(ownerKey, rawWrapper.Unwrap(legacyRawMk3));
    }

    private static string BuildLegacyRawMk3(byte[] ownerKey)
    {
        var legacyV3Key = HKDF.DeriveKey(HashAlgorithmName.SHA256, TestMasterBytes, 32, info: MasterKeyWrapper.OwnerKeysContext.ToArray());
        var rawPayload = new byte[12 + 16 + ownerKey.Length];
        RandomNumberGenerator.Fill(rawPayload.AsSpan(0, 12));
        using (var aes = new AesGcm(legacyV3Key, 16))
        {
            aes.Encrypt(rawPayload.AsSpan(0, 12), ownerKey, rawPayload.AsSpan(28), rawPayload.AsSpan(12, 16));
        }

        return MasterKeyWrapper.LegacyPrefix + Convert.ToBase64String(rawPayload);
    }

    [Fact]
    public async Task LocalSecretSealer_emits_brain2_and_dual_opens_legacy_brain_envelopes_without_creating_keys()
    {
        var custody = new ConfiguredMasterKeyCustody(TestMasterBytes);
        var legacyBrainKey = SecretCipher.NewKey();
        var reader = new StubLegacyBrainKeyReader(new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["brain-legacy"] = legacyBrainKey,
        });
        var sealer = new LocalSecretSealer(custody, new MasterKeyWrapper(custody, TestMasterBytes), reader);

        var v2 = await sealer.Seal("brain-new", "token", "dummy-value-one-one-one");
        Assert.StartsWith("brain2:", v2.KeyId, StringComparison.Ordinal);
        Assert.Equal("dummy-value-one-one-one", await sealer.Open("brain-new", v2));
        Assert.Equal(0, reader.Calls);

        await AssertLegacyCustodyEnvelopeOpensAsync(sealer, custody, reader);
        await AssertLegacyStorageEnvelopesOpenAsync(sealer, legacyBrainKey, reader);
    }

    private static async Task AssertLegacyCustodyEnvelopeOpensAsync(
        LocalSecretSealer sealer,
        ConfiguredMasterKeyCustody custody,
        StubLegacyBrainKeyReader reader)
    {
        var dataKey1 = SecretCipher.NewKey();
        var legacyCustodySealed = new SealedSecret
        {
            KeyId = "brain:" + Convert.ToBase64String(custody.Wrap("brain-custody", "brain-secret", dataKey1)),
            Cipher = V1Seal(dataKey1, "custody-secret-value"),
        };
        Assert.Equal("custody-secret-value", await sealer.Open("brain-custody", legacyCustodySealed));
        Assert.Equal(0, reader.Calls);
    }

    private static async Task AssertLegacyStorageEnvelopesOpenAsync(
        LocalSecretSealer sealer,
        byte[] legacyBrainKey,
        StubLegacyBrainKeyReader reader)
    {
        var dataKey2 = SecretCipher.NewKey();
        var legacyStorageSealed = new SealedSecret
        {
            KeyId = "brain:" + V1Seal(legacyBrainKey, Convert.ToBase64String(dataKey2)),
            Cipher = V1Seal(dataKey2, "legacy-storage-secret-value"),
        };
        Assert.Equal("legacy-storage-secret-value", await sealer.Open("brain-legacy", legacyStorageSealed));
        Assert.Equal(1, reader.Calls);

        var legacyV1Sealed = new SealedSecret
        {
            KeyId = "brain:v1:" + V1Seal(legacyBrainKey, Convert.ToBase64String(dataKey2)),
            Cipher = V1Seal(dataKey2, "legacy-v1-secret-value"),
        };
        Assert.Equal("legacy-v1-secret-value", await sealer.Open("brain-legacy", legacyV1Sealed));
        Assert.Equal(2, reader.Calls);

        await Assert.ThrowsAsync<CryptographicException>(() => sealer.Open("brain-missing", legacyStorageSealed));
        Assert.False(reader.CreatedAnyKey);
    }

    [Fact]
    public async Task CachingSecretValueSource_write_through_ttl_app_refusal_and_fail_closed()
    {
        var clock = new MutableClock(new DateTimeOffset(2026, 11, 27, 1, 0, 0, TimeSpan.Zero));
        await using var os = TestOS.Local();
        var loadCalls = 0;
        var backendDown = false;
        var backing = new List<string> { "short", "dummy-alpha-aaa", "dummy-alpha-aaa-longer" };
        var cache = new CachingSecretValueSource(
            (_, _) =>
            {
                loadCalls++;
                return backendDown ? throw new IOException("External vault unreachable") : ValueTask.FromResult<IReadOnlyList<string>>([.. backing]);
            },
            os.Callers,
            clock,
            TimeSpan.FromMinutes(5));

        var brain = new BrainId("brain-1");
        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", brain)))
        {
            await AssertCacheCycleAsync(cache, clock, () => loadCalls, () => backendDown = true);
        }

        using (os.Edge.Enter(os.Edge.App("sandbox", new Actor.Person("alice", "acc-1"), brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await cache.CurrentValues(TestContext.Current.CancellationToken));
        }
    }

    private static async Task AssertCacheCycleAsync(
        CachingSecretValueSource cache,
        MutableClock clock,
        Func<int> getLoadCalls,
        Action tripBackend)
    {
        var ct = TestContext.Current.CancellationToken;
        var values = await cache.CurrentValues(ct);
        Assert.Equal(["dummy-alpha-aaa-longer", "dummy-alpha-aaa"], values);
        Assert.Equal(1, getLoadCalls());

        var cached = await cache.CurrentValues(ct);
        Assert.Equal(values, cached);
        Assert.Equal(1, getLoadCalls());

        cache.NotifySet("alice", "dummy-beta-bbbbbbbbbbbbbb");
        var afterSet = await cache.CurrentValues(ct);
        Assert.Equal("dummy-beta-bbbbbbbbbbbbbb", afterSet[0]);
        Assert.Equal(1, getLoadCalls());

        cache.NotifyRemove("alice");
        _ = await cache.CurrentValues(ct);
        Assert.Equal(2, getLoadCalls());

        clock.Advance(TimeSpan.FromMinutes(6));
        tripBackend();
        await Assert.ThrowsAsync<IOException>(async () => await cache.CurrentValues(ct));
    }

    [Fact]
    public void SecretCoordinate_is_deterministic_collision_free_and_keyvault_safe()
    {
        var c1 = SecretCoordinate.Format("prod-east", "alice", "openai:api-key", "person");
        var c2 = SecretCoordinate.Format("prod-east", "alice", "openai:api-key", "person");
        var c3 = SecretCoordinate.Format("prod-east", "bob", "openai:api-key", "person");
        var c4 = SecretCoordinate.Format("prod-west", "alice", "openai:api-key", "person");

        Assert.Equal(c1, c2);
        Assert.NotEqual(c1, c3);
        Assert.NotEqual(c1, c4);
        Assert.StartsWith("db-", c1, StringComparison.Ordinal);
        Assert.StartsWith(SecretCoordinate.OwnerPrefix("prod-east", "alice", "person"), c1, StringComparison.Ordinal);
        Assert.All(c1, ch => Assert.True(char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch == '-'));

        Assert.NotEqual(
            SecretCoordinate.FormatAad("prod-east", "alice", "openai:api-key"),
            SecretCoordinate.FormatAad("prod-east", "bob", "openai:api-key"));
        Assert.NotEqual(
            SecretCoordinate.FormatAad("a|b", "c", "d"),
            SecretCoordinate.FormatAad("a", "b|c", "d"));
    }

    private static string V1Seal(byte[] key, string plaintext)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[12 + 16 + plain.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(output.AsSpan(0, 12), plain, output.AsSpan(28), output.AsSpan(12, 16));
        return Convert.ToBase64String(output);
    }

    private sealed class StubLegacyBrainKeyReader(Dictionary<string, byte[]> keys) : ILegacyBrainKeyReader
    {
        public int Calls { get; private set; }
        public bool CreatedAnyKey { get; }

        public Task<byte[]?> TryGetExistingAsync(string brainId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(keys.TryGetValue(brainId, out var key) ? key : null);
        }
    }

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}
