using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Decisions;
using IntoChat.OS.Modules.AI.Decisions;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Deterministic, Native-AOT-safe binary weight serializer (FP32 and FP16) and Ed25519
/// certificate/bundle signer for portable <see cref="SkillBundle"/> decision heads.
/// </summary>
internal static class SkillWeightSerializer
{
    private const uint Magic = 0x48574349; // "ICWH"
    private const byte FormatVersionLegacy = 1;
    private const byte FormatVersion = 2;
    private const byte PrecisionFp32 = 0;
    private const byte PrecisionFp16 = 1;
    private const int HeaderBytes = 16;
    private const int MetadataDigestBytes = 32;

    public static byte[] ComputeMetadataDigest(CompiledHeadBlobRef headRef)
    {
        ArgumentNullException.ThrowIfNull(headRef);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"icwh-meta-v2|{headRef.HeadId}|{headRef.Domain}|{headRef.HeadKind}|{headRef.VectorTagProfile}|{headRef.ReaderRevision}|{headRef.Representation}|{headRef.Dimensions}|{headRef.Temperature:R}|{headRef.AbstentionThreshold:R}");
        foreach (var action in headRef.Actions ?? [])
        {
            sb.Append('|').Append(action);
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    public static (CompiledHeadBlobRef HeadRef, SkillWeightBlob Blob, byte[] RawBytes) Serialize(
        CompiledDecisionHead head,
        bool useFloat16 = false)
    {
        ArgumentNullException.ThrowIfNull(head);

        var weights = head.Weights ?? [];
        var biases = head.Biases ?? [];
        var elemBytes = useFloat16 ? 2 : 4;
        var headRefUnsigned = new CompiledHeadBlobRef(
            HeadId: head.HeadId,
            Domain: head.Domain,
            HeadKind: head.Kind.ToString(),
            VectorTagProfile: head.Tag.Encoder,
            ReaderRevision: head.Tag.ReaderRevision,
            Representation: head.Tag.Representation,
            Dimensions: head.Tag.Dimensions,
            Actions: head.Actions ?? [],
            Temperature: head.Temperature,
            AbstentionThreshold: head.AbstentionThreshold,
            ReportEce: head.ReportEce,
            IsCalibrated: head.IsCalibrated,
            WeightsCasSha256: string.Empty,
            WeightsByteLength: 0L);

        var metaDigest = ComputeMetadataDigest(headRefUnsigned);
        var totalBytes = HeaderBytes + ((weights.Length + biases.Length) * elemBytes) + MetadataDigestBytes;
        var buffer = new byte[totalBytes];
        var span = buffer.AsSpan();

        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], Magic);
        span[4] = FormatVersion;
        span[5] = useFloat16 ? PrecisionFp16 : PrecisionFp32;
        span[6] = 0;
        span[7] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(span[8..12], weights.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..16], biases.Length);

        var offset = HeaderBytes;
        if (useFloat16)
        {
            for (var i = 0; i < weights.Length; i++)
            {
                BinaryPrimitives.WriteHalfLittleEndian(span.Slice(offset, 2), (Half)weights[i]);
                offset += 2;
            }

            for (var i = 0; i < biases.Length; i++)
            {
                BinaryPrimitives.WriteHalfLittleEndian(span.Slice(offset, 2), (Half)biases[i]);
                offset += 2;
            }
        }
        else
        {
            for (var i = 0; i < weights.Length; i++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), weights[i]);
                offset += 4;
            }

            for (var i = 0; i < biases.Length; i++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(span.Slice(offset, 4), biases[i]);
                offset += 4;
            }
        }

        metaDigest.CopyTo(span.Slice(offset, MetadataDigestBytes));

        var casSha = Convert.ToHexStringLower(SHA256.HashData(buffer));
        var blob = new SkillWeightBlob(casSha, Convert.ToBase64String(buffer));
        var headRef = headRefUnsigned with
        {
            WeightsCasSha256 = casSha,
            WeightsByteLength = buffer.LongLength,
        };

        return (headRef, blob, buffer);
    }

    public static (CompiledHeadBlobRef HeadRef, SkillWeightBlob Blob, byte[] RawBytes) SerializeDto(
        CompiledDecisionHeadDto dto,
        bool useFloat16 = false)
        => Serialize(FromDto(dto), useFloat16);

    public static CompiledDecisionHead Deserialize(CompiledHeadBlobRef headRef, SkillWeightBlob blob)
    {
        ArgumentNullException.ThrowIfNull(headRef);
        ArgumentNullException.ThrowIfNull(blob);

        var raw = Convert.FromBase64String(blob.BlobBase64 ?? string.Empty);
        var actualSha = Convert.ToHexStringLower(SHA256.HashData(raw));
        if (!string.Equals(actualSha, blob.CasSha256, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actualSha, headRef.WeightsCasSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Weight blob SHA-256 mismatch for head '{headRef.HeadId}'.");
        }

        if (raw.Length != headRef.WeightsByteLength || raw.Length < HeaderBytes)
        {
            throw new InvalidDataException($"Weight blob byte length mismatch for head '{headRef.HeadId}'.");
        }

        var span = raw.AsSpan();
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(span[0..4]);
        var version = span[4];
        if (magic != Magic || (version != FormatVersion && version != FormatVersionLegacy))
        {
            throw new InvalidDataException($"Unsupported weight blob format for head '{headRef.HeadId}'.");
        }

        var precision = span[5];
        var weightCount = BinaryPrimitives.ReadInt32LittleEndian(span[8..12]);
        var biasCount = BinaryPrimitives.ReadInt32LittleEndian(span[12..16]);
        if (weightCount < 0 || biasCount < 0)
        {
            throw new InvalidDataException($"Negative weight or bias count in head '{headRef.HeadId}'.");
        }

        var elemBytes = precision switch
        {
            PrecisionFp32 => 4,
            PrecisionFp16 => 2,
            _ => throw new InvalidDataException($"Unknown precision tag {precision} in head '{headRef.HeadId}'."),
        };

        var payloadBytes = (long)(weightCount + biasCount) * elemBytes;
        var expectedLength = HeaderBytes + payloadBytes + (version >= FormatVersion ? MetadataDigestBytes : 0L);
        if (raw.Length != expectedLength)
        {
            throw new InvalidDataException($"Corrupt weight blob payload length for head '{headRef.HeadId}'.");
        }

        if (version >= FormatVersion)
        {
            var expectedMeta = ComputeMetadataDigest(headRef);
            var actualMeta = span.Slice((int)(HeaderBytes + payloadBytes), MetadataDigestBytes);
            if (!CryptographicOperations.FixedTimeEquals(expectedMeta, actualMeta))
            {
                throw new InvalidDataException($"CompiledHead metadata digest mismatch for head '{headRef.HeadId}'.");
            }
        }

        var weights = new float[weightCount];
        var biases = new float[biasCount];
        var offset = HeaderBytes;

        if (precision == PrecisionFp16)
        {
            for (var i = 0; i < weightCount; i++)
            {
                weights[i] = (float)BinaryPrimitives.ReadHalfLittleEndian(span.Slice(offset, 2));
                offset += 2;
            }

            for (var i = 0; i < biasCount; i++)
            {
                biases[i] = (float)BinaryPrimitives.ReadHalfLittleEndian(span.Slice(offset, 2));
                offset += 2;
            }
        }
        else
        {
            for (var i = 0; i < weightCount; i++)
            {
                weights[i] = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(offset, 4));
                offset += 4;
            }

            for (var i = 0; i < biasCount; i++)
            {
                biases[i] = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(offset, 4));
                offset += 4;
            }
        }

        var kind = Enum.TryParse<HeadKind>(headRef.HeadKind, ignoreCase: true, out var parsedKind)
            ? parsedKind
            : HeadKind.CosineAbstention;
        var tag = new VectorTag(
            Encoder: headRef.VectorTagProfile,
            ReaderRevision: Math.Max(1, headRef.ReaderRevision),
            Representation: headRef.Representation,
            Dimensions: Math.Max(1, headRef.Dimensions),
            Fields: ["context"]);
        var actions = headRef.Actions ?? [];
        var sha = CompiledDecisionHead.ComputeWeightsSha256(
            kind,
            tag,
            actions,
            weights,
            biases,
            headRef.Temperature,
            headRef.AbstentionThreshold);

        return new CompiledDecisionHead(
            HeadId: headRef.HeadId,
            Domain: headRef.Domain,
            Kind: kind,
            Tag: tag,
            Actions: actions,
            Weights: weights,
            Biases: biases,
            Temperature: headRef.Temperature,
            AbstentionThreshold: headRef.AbstentionThreshold,
            ReportEce: headRef.ReportEce,
            IsCalibrated: headRef.IsCalibrated,
            WeightsSha256: sha);
    }

    public static CompiledDecisionHeadDto ToDto(CompiledDecisionHead head) => new(
        HeadId: head.HeadId,
        Domain: head.Domain,
        HeadKind: head.Kind.ToString(),
        VectorTagProfile: head.Tag.Encoder,
        ReaderRevision: head.Tag.ReaderRevision,
        Representation: head.Tag.Representation,
        Dimensions: head.Tag.Dimensions,
        Actions: head.Actions,
        Weights: head.Weights,
        Biases: head.Biases,
        Temperature: head.Temperature,
        AbstentionThreshold: head.AbstentionThreshold,
        ReportEce: head.ReportEce,
        IsCalibrated: head.IsCalibrated,
        WeightsSha256: head.WeightsSha256);

    public static CompiledDecisionHead FromDto(CompiledDecisionHeadDto dto)
    {
        var kind = Enum.TryParse<HeadKind>(dto.HeadKind, ignoreCase: true, out var parsed)
            ? parsed
            : HeadKind.CosineAbstention;
        var tag = new VectorTag(
            Encoder: dto.VectorTagProfile,
            ReaderRevision: Math.Max(1, dto.ReaderRevision),
            Representation: dto.Representation,
            Dimensions: Math.Max(1, dto.Dimensions),
            Fields: ["context"]);
        return new CompiledDecisionHead(
            dto.HeadId,
            dto.Domain,
            kind,
            tag,
            dto.Actions ?? [],
            dto.Weights ?? [],
            dto.Biases ?? [],
            dto.Temperature,
            dto.AbstentionThreshold,
            dto.ReportEce,
            dto.IsCalibrated,
            dto.WeightsSha256);
    }
}

/// <summary>
/// Ed25519 signature minting and verification for <see cref="EvalCertificate"/> and <see cref="SkillBundle"/>.
/// </summary>
internal static class SkillBundleSigning
{
    public const int PublicKeyBytes = 32;
    public const int PrivateKeyBytes = 32;
    public const int SignatureBytes = 64;

    private static readonly Lazy<(byte[] PrivateKey32, byte[] PublicKey32)> ShippedKeyPair = new(static () =>
    {
        var seed = SHA256.HashData("intochat-first-party-skill-ed25519-publisher-v1"u8);
        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        var pub = priv.GeneratePublicKey();
        return (priv.GetEncoded(), pub.GetEncoded());
    });

    public static (byte[] PrivateKey32, byte[] PublicKey32) GetShippedPublisherKeyPair() => ShippedKeyPair.Value;

    public static (byte[] PrivateKey32, byte[] PublicKey32) DeriveDeterministicKeyPair(string publisherSeed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisherSeed);
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes($"intochat-skill-publisher-v1:{publisherSeed.Trim()}"));
        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        var pub = priv.GeneratePublicKey();
        return (priv.GetEncoded(), pub.GetEncoded());
    }

    public static (byte[] PrivateKey32, byte[] PublicKey32) GenerateRandomKeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        return (
            ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded(),
            ((Ed25519PublicKeyParameters)pair.Public).GetEncoded());
    }

    public static byte[] BuildCertificatePayload(EvalCertificate cert)
    {
        ArgumentNullException.ThrowIfNull(cert);
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"intochat-skill-cert-v1\nsha256={cert.BundleSha256.ToLowerInvariant()}\nepoch={cert.Epoch}\npass={cert.HeldOutPassAt1:R}\nbase={cert.BaselinePassAt1:R}\noffload={cert.OffloadRatio:R}\nece={cert.ExpectedCalibrationError:R}\nfoils={cert.FoilFalsePositives}\nbdd_pass={cert.BddPassedCount}\nbdd_total={cert.BddTotalCount}\nissued={cert.IssuedAt.UtcTicks}\n");
        return Encoding.UTF8.GetBytes(text);
    }

    public static byte[] BuildBundlePayload(string bundleSha256, string certSignatureBase64)
        => Encoding.UTF8.GetBytes($"intochat-skill-bundle-v1|{bundleSha256.ToLowerInvariant()}|{certSignatureBase64}");

    public static SkillBundle SignBundle(
        SkillBundle unsignedBundle,
        ReadOnlySpan<byte> privateKey32,
        ReadOnlySpan<byte> publicKey32)
    {
        ArgumentNullException.ThrowIfNull(unsignedBundle);
        if (privateKey32.Length != PrivateKeyBytes)
        {
            throw new ArgumentException($"Ed25519 private key must be {PrivateKeyBytes} bytes.", nameof(privateKey32));
        }

        if (publicKey32.Length != PublicKeyBytes)
        {
            throw new ArgumentException($"Ed25519 public key must be {PublicKeyBytes} bytes.", nameof(publicKey32));
        }

        var digest = SkillBundle.ComputeDigest(
            unsignedBundle.Manifest,
            unsignedBundle.CompiledHeads,
            unsignedBundle.WeightBlobs,
            unsignedBundle.Expertise,
            unsignedBundle.Scripts,
            unsignedBundle.FeatureFiles,
            unsignedBundle.OwnerRules);

        var certUnsigned = unsignedBundle.EvalCertificate with
        {
            BundleSha256 = digest,
            SignerPublicKey = Convert.ToHexStringLower(publicKey32),
        };

        var privParams = new Ed25519PrivateKeyParameters(privateKey32.ToArray(), 0);
        var certSig = SignBytes(privParams, BuildCertificatePayload(certUnsigned));
        var certSigB64 = Convert.ToBase64String(certSig);
        var signedCert = certUnsigned with { SignatureBase64 = certSigB64 };

        var bundleSig = SignBytes(privParams, BuildBundlePayload(digest, certSigB64));
        var bundleSigB64 = Convert.ToBase64String(bundleSig);

        var finalizedManifest = unsignedBundle.Manifest with
        {
            CompiledHeadCount = unsignedBundle.CompiledHeads.Length,
            ZettelCount = unsignedBundle.Expertise?.Zettels?.Length ?? 0,
            RuleCount = unsignedBundle.Expertise?.Rules?.Length ?? 0,
            ScriptCount = unsignedBundle.Scripts.Length,
            FeatureCount = unsignedBundle.FeatureFiles.Length,
            OwnerRuleCount = unsignedBundle.OwnerRules?.Length ?? unsignedBundle.Manifest.OwnerRuleCount,
            Sha256 = digest,
        };

        var provisional = unsignedBundle with
        {
            Manifest = finalizedManifest,
            EvalCertificate = signedCert,
            PublisherSignatureBase64 = bundleSigB64,
            Sha256 = digest,
        };

        var totalBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            provisional,
            MarketplaceContractsJson.Default.SkillBundle).LongLength;

        if (totalBytes != provisional.Manifest.TotalSizeBytes)
        {
            // TotalSizeBytes is excluded from SkillBundle.ComputeDigest, so updating it preserves the exact digest.
            provisional = provisional with
            {
                Manifest = provisional.Manifest with { TotalSizeBytes = totalBytes },
            };
        }

        return provisional;
    }

    public static bool VerifyBundleSignature(SkillBundle bundle, out string? error)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        error = null;

        if (string.IsNullOrWhiteSpace(bundle.Sha256)
            || string.IsNullOrWhiteSpace(bundle.Manifest.Sha256)
            || !string.Equals(bundle.Sha256, bundle.Manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "SkillBundle manifest SHA-256 does not match bundle SHA-256.";
            return false;
        }

        var expectedDigest = SkillBundle.ComputeDigest(
            bundle.Manifest,
            bundle.CompiledHeads,
            bundle.WeightBlobs,
            bundle.Expertise,
            bundle.Scripts,
            bundle.FeatureFiles,
            bundle.OwnerRules);
        if (!string.Equals(expectedDigest, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = $"SkillBundle content digest mismatch: expected '{expectedDigest}', got '{bundle.Sha256}'.";
            return false;
        }

        var cert = bundle.EvalCertificate;
        if (cert is null
            || !string.Equals(cert.BundleSha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "EvalCertificate BundleSha256 does not match SkillBundle SHA-256.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(cert.SignerPublicKey)
            || cert.SignerPublicKey.Length != PublicKeyBytes * 2
            || !cert.SignerPublicKey.All(Uri.IsHexDigit))
        {
            error = "EvalCertificate SignerPublicKey must be a 64-char Ed25519 hex key.";
            return false;
        }

        byte[] pubBytes;
        byte[] certSigBytes;
        byte[] bundleSigBytes;
        try
        {
            pubBytes = Convert.FromHexString(cert.SignerPublicKey);
            certSigBytes = Convert.FromBase64String(cert.SignatureBase64 ?? string.Empty);
            bundleSigBytes = Convert.FromBase64String(bundle.PublisherSignatureBase64 ?? string.Empty);
        }
        catch (FormatException ex)
        {
            error = $"Malformed Ed25519 key or signature encoding: {ex.Message}";
            return false;
        }

        if (certSigBytes.Length != SignatureBytes || bundleSigBytes.Length != SignatureBytes)
        {
            error = "Missing or malformed 64-byte Ed25519 signature.";
            return false;
        }

        var pubParams = new Ed25519PublicKeyParameters(pubBytes, 0);
        if (!VerifyBytes(pubParams, BuildCertificatePayload(cert), certSigBytes))
        {
            error = "EvalCertificate Ed25519 signature verification failed.";
            return false;
        }

        if (!VerifyBytes(pubParams, BuildBundlePayload(bundle.Sha256, cert.SignatureBase64 ?? string.Empty), bundleSigBytes))
        {
            error = "SkillBundle PublisherSignatureBase64 Ed25519 verification failed.";
            return false;
        }

        return true;
    }

    private static byte[] SignBytes(Ed25519PrivateKeyParameters privateKey, byte[] payload)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, privateKey);
        signer.BlockUpdate(payload, 0, payload.Length);
        return signer.GenerateSignature();
    }

    private static bool VerifyBytes(Ed25519PublicKeyParameters publicKey, byte[] payload, byte[] signature)
    {
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, publicKey);
        verifier.BlockUpdate(payload, 0, payload.Length);
        return verifier.VerifySignature(signature);
    }
}
