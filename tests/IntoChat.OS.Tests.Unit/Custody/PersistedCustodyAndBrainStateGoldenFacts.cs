using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Tests.Unit.Custody;

/// <summary>
/// Pins frozen golden cryptographic and JSON wire vectors for every persisted custody and sealed-state format
/// (<see cref="FileMasterKeyCustody"/>, <see cref="LocalSecretSealer"/>, <see cref="DeviceCredentials"/> /
/// <see cref="DeviceLinkJson"/>, and <see cref="ZeroKnowledgeShardSealer"/>) so zero-wipe compatibility is
/// guaranteed across all Sovereign OS custody refactorings.
/// </summary>
public sealed class PersistedCustodyAndBrainStateGoldenFacts
{
    private const string SyntheticRootHex = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";
    private const string AccountId = "brain-golden-1";

    private const string FrozenWrappedFrameHex =
        "101112131415161718191a1bff80335deac0a1e0110143b832b5b06a6ede614e6f5fc6e13113450e68d12d08b11483c8c187a83d896e04d0ed0d0d2a";

    private const string FrozenVaultKeyIdV2 =
        "brain2:ISIjJCUmJygpKissbuMs284k/sPsd1F5kVpIglF1X/4sr+KVJRLYT9d0s2VnRUtvsT6cb8SosJfwggkV";

    private const string FrozenVaultCipherBase64 =
        "AjEyMzQ1Njc4OTo7PFoHEfNqrNvnKqapTO8W8eN+PfFn9o+wUjgwRrM4DZKIe9d1df/6x+VqPrpWcRmX6J3X";

    private const string FrozenShardFrameHex =
        "0110ab9355c3677aeb76d09756e75316bb17cd8a72a76803776a477d9fcb681138adb3639d94c946a5e0f901629e818cd1796cea9d992d7780e1fa0c3115d510b0dd2bcae0c6f749b90f87590ac52b84b7af7fddbb76a98d849876286990a51b2d57a78c271a24cb8f8de0cad106aacb3b";

    private const string FrozenShardCid =
        "f8a47d8c21086ac308948be09ac3ba5814165f08a14ced74e57a0124f212e40c";

    private const string FrozenDeviceLinkSecretsJson =
        "{\"server\":\"https://cloud.intochat.test/\",\"credentialId\":\"cred-golden-01\",\"accessToken\":\"tok-access-golden\",\"accessExpiresAt\":\"2030-01-01T00:00:00+00:00\",\"refreshToken\":\"tok-refresh-golden\",\"refreshExpiresAt\":\"2030-06-01T00:00:00+00:00\",\"privateKeyPkcs8\":\"AQIDBAUGBwg=\"}";

    [Fact]
    public async Task FrozenGoldenCiphertextVectorsUnwrapIdenticallyAcrossCustodyRefactorings()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("golden-custody-").FullName;
        try
        {
            var rootBytes = Convert.FromHexString(SyntheticRootHex);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "master-key"), rootBytes, ct);

            // 1. FileMasterKeyCustody HKDF 'master|{accountId}' + Aead.OpenFrame
            var custody = new FileMasterKeyCustody(tempDir);
            var unwrappedLogKey = custody.Unwrap(AccountId, "brain-log-key", Convert.FromHexString(FrozenWrappedFrameHex));
            Assert.Equal(Enumerable.Repeat((byte)0xA5, 32).ToArray(), unwrappedLogKey);

            // 2. LocalSecretSealer brain2: + SecretCipher v2 AEAD frame
            var sealer = new LocalSecretSealer(custody);
            var openedSecret = await sealer.Open(
                AccountId,
                new SealedSecret
                {
                    KeyId = FrozenVaultKeyIdV2,
                    Cipher = FrozenVaultCipherBase64,
                });
            Assert.Equal("sovereign-custody-golden-secret-v1", openedSecret);

            // 3. DeviceCredentials + DeviceLinkJson camelCase wire frame
            var protectorKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, rootBytes, Aead.KeySize, info: "test-device-link"u8.ToArray());
            var protector = new DeterministicAeadProtector(protectorKey);
            var linkPath = Path.Combine(tempDir, "devices", "link.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            await File.WriteAllBytesAsync(linkPath, protector.Protect(Encoding.UTF8.GetBytes(FrozenDeviceLinkSecretsJson)), ct);

            var credentials = new DeviceCredentials(protector, linkPath);
            Assert.Equal(new Uri("https://cloud.intochat.test/"), credentials.TryReadServerUri());
            var readSecrets = await credentials.Read(ct);
            Assert.NotNull(readSecrets);
            Assert.Equal("cred-golden-01", readSecrets.CredentialId);
            Assert.Equal("tok-access-golden", readSecrets.AccessToken);
            Assert.Equal("tok-refresh-golden", readSecrets.RefreshToken);
            Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], readSecrets.PrivateKeyPkcs8);

            // 4. ZeroKnowledgeShardSealer convergent SIV chunk + P-256 EncryptedBrainManifest signature
            var brainId = new BrainId(AccountId);
            var expectedPlainShard = Encoding.UTF8.GetBytes("IntoChat Sovereign OS Zero-Knowledge Convergent Shard Payload v1");
            var (sealedCid, sealedFrame) = ZeroKnowledgeShardSealer.SealShard(rootBytes, brainId, 0, expectedPlainShard);
            Assert.Equal(FrozenShardCid, sealedCid.Value);
            Assert.Equal(FrozenShardFrameHex, Convert.ToHexStringLower(sealedFrame));

            var openedShard = ZeroKnowledgeShardSealer.OpenShard(
                rootBytes,
                brainId,
                0,
                ShardCid.Parse(FrozenShardCid),
                Convert.FromHexString(FrozenShardFrameHex));
            Assert.Equal(expectedPlainShard, openedShard);

            using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var createdAt = DateTimeOffset.FromUnixTimeMilliseconds(1900000000000L);
            var manifest = ZeroKnowledgeShardSealer.SignManifest(
                brainId,
                sequence: 42,
                orderedShards: [sealedCid],
                totalCiphertextBytes: sealedFrame.Length,
                createdAtUtc: createdAt,
                ownerSigningKey: ownerKey);
            Assert.True(ZeroKnowledgeShardSealer.VerifyManifest(manifest, ownerKey.ExportSubjectPublicKeyInfo()));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class DeterministicAeadProtector(byte[] key) : IMachineKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => Aead.Seal(key, "device-link-golden", plaintext);

        public byte[] Unprotect(byte[] stored) => Aead.Open(key, "device-link-golden", stored);
    }
}
