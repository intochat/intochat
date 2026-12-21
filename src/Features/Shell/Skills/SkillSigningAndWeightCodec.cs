using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Contracts.Decisions;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.OS.Apps.Skills;

internal static class SkillSigningAndWeightCodec
{
    private const uint Magic = 0x48574349;
    private const byte FormatVersion = 2;
    private const int HeaderBytes = 16;
    private const int MetadataDigestBytes = 32;

    private static readonly Lazy<(byte[] PrivateKey32, byte[] PublicKey32)> ShippedKeyPair = new(static () =>
    {
        var seed = SHA256.HashData("intochat-first-party-skill-ed25519-publisher-v1"u8);
        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        return (priv.GetEncoded(), priv.GeneratePublicKey().GetEncoded());
    });

    public static string NormalizeSkillId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return string.Empty;
        }

        var trimmed = rawId.Trim().TrimStart('@');
        if (trimmed.StartsWith("exp:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["exp:".Length..].Trim().TrimStart('@');
        }

        return trimmed.ToLowerInvariant() switch
        {
            "creativestudio" or "creative-studio" or "into-chat/creative-studio" or "intochat/creative-studio" => "intochat/creative-studio",
            "removebackground" or "remove-background" or "smart-remove-background" or "into-chat/remove-background" or "intochat/remove-background" or "intochat/smart-remove-background" => "intochat/remove-background",
            "softwareengineering" or "software-engineering" or "into-chat/software-engineering" or "intochat/software-engineering" => "intochat/software-engineering",
            _ => trimmed,
        };
    }

    public static (CompiledHeadBlobRef HeadRef, SkillWeightBlob Blob) SerializeHead(CompiledDecisionHead head)
    {
        var weights = head.Weights ?? [];
        var biases = head.Biases ?? [];
        var headRefUnsigned = CreateUnsignedRef(head);
        var metaDigest = ComputeMetadataDigest(headRefUnsigned);
        var buffer = new byte[HeaderBytes + ((weights.Length + biases.Length) * 4) + MetadataDigestBytes];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span[..4], Magic);
        span[4] = FormatVersion;
        span[5] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), (ushort)head.Actions.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), weights.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(12, 4), biases.Length);
        MemoryMarshal.AsBytes(weights.AsSpan()).CopyTo(span.Slice(HeaderBytes, weights.Length * 4));
        MemoryMarshal.AsBytes(biases.AsSpan()).CopyTo(span.Slice(HeaderBytes + (weights.Length * 4), biases.Length * 4));
        metaDigest.CopyTo(span.Slice(HeaderBytes + ((weights.Length + biases.Length) * 4), MetadataDigestBytes));
        var casSha = Convert.ToHexStringLower(SHA256.HashData(buffer));
        return (headRefUnsigned with { WeightsCasSha256 = casSha, WeightsByteLength = buffer.LongLength }, new SkillWeightBlob(casSha, Convert.ToBase64String(buffer)));
    }

    public static SkillBundle SignShippedBundle(SkillBundle unsignedBundle)
    {
        var (privateKey32, publicKey32) = ShippedKeyPair.Value;
        var digest = SkillBundle.ComputeDigest(
            unsignedBundle.Manifest,
            unsignedBundle.CompiledHeads,
            unsignedBundle.WeightBlobs,
            unsignedBundle.Expertise,
            unsignedBundle.Scripts,
            unsignedBundle.FeatureFiles,
            unsignedBundle.OwnerRules);
        var privParams = new Ed25519PrivateKeyParameters(privateKey32, 0);
        var certUnsigned = unsignedBundle.EvalCertificate with { BundleSha256 = digest, SignerPublicKey = Convert.ToHexStringLower(publicKey32) };
        var certSigB64 = Convert.ToBase64String(SignBytes(privParams, BuildCertificatePayload(certUnsigned)));
        var bundleSigB64 = Convert.ToBase64String(SignBytes(privParams, BuildBundlePayload(digest, certSigB64)));
        var provisional = unsignedBundle with
        {
            Manifest = FinalizeManifest(unsignedBundle, digest),
            EvalCertificate = certUnsigned with { SignatureBase64 = certSigB64 },
            PublisherSignatureBase64 = bundleSigB64,
            Sha256 = digest,
        };
        var totalBytes = JsonSerializer.SerializeToUtf8Bytes(provisional, MarketplaceContractsJson.Default.SkillBundle).LongLength;
        return totalBytes != provisional.Manifest.TotalSizeBytes
            ? provisional with { Manifest = provisional.Manifest with { TotalSizeBytes = totalBytes } }
            : provisional;
    }

    public static int CountGherkinScenarios(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return 0;
        }

        var count = 0;
        foreach (var line in featureText.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    private static CompiledHeadBlobRef CreateUnsignedRef(CompiledDecisionHead head) => new(
        head.HeadId,
        head.Domain,
        head.Kind.ToString(),
        head.Tag.Encoder,
        head.Tag.ReaderRevision,
        head.Tag.Representation,
        head.Tag.Dimensions,
        head.Actions,
        head.Temperature,
        head.AbstentionThreshold,
        head.ReportEce,
        head.IsCalibrated,
        string.Empty,
        0L);

    private static byte[] ComputeMetadataDigest(CompiledHeadBlobRef headRef)
    {
        var sb = new StringBuilder();
        _ = sb.Append(CultureInfo.InvariantCulture, $"icwh-meta-v2|{headRef.HeadId}|{headRef.Domain}|{headRef.HeadKind}|{headRef.VectorTagProfile}|{headRef.ReaderRevision}|{headRef.Representation}|{headRef.Dimensions}|{headRef.Temperature:R}|{headRef.AbstentionThreshold:R}");
        foreach (var action in headRef.Actions ?? [])
        {
            _ = sb.Append('|').Append(action);
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    private static byte[] BuildCertificatePayload(EvalCertificate cert)
    {
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"intochat-skill-cert-v1\nsha256={cert.BundleSha256.ToLowerInvariant()}\nepoch={cert.Epoch}\npass={cert.HeldOutPassAt1:R}\nbase={cert.BaselinePassAt1:R}\noffload={cert.OffloadRatio:R}\nece={cert.ExpectedCalibrationError:R}\nfoils={cert.FoilFalsePositives}\nbdd_pass={cert.BddPassedCount}\nbdd_total={cert.BddTotalCount}\nissued={cert.IssuedAt.UtcTicks}\n");
        return Encoding.UTF8.GetBytes(text);
    }

    private static byte[] BuildBundlePayload(string bundleSha256, string certSignatureBase64)
        => Encoding.UTF8.GetBytes($"intochat-skill-bundle-v1|{bundleSha256.ToLowerInvariant()}|{certSignatureBase64}");

    private static SkillManifest FinalizeManifest(SkillBundle bundle, string digest)
        => bundle.Manifest with
        {
            Sha256 = digest,
            CompiledHeadCount = bundle.CompiledHeads?.Length ?? 0,
            ZettelCount = bundle.Expertise?.Zettels?.Length ?? 0,
            RuleCount = bundle.Expertise?.Rules?.Length ?? 0,
            ScriptCount = bundle.Scripts?.Length ?? 0,
            FeatureCount = bundle.FeatureFiles?.Length ?? 0,
            OwnerRuleCount = bundle.OwnerRules?.Length ?? 0,
        };

    private static byte[] SignBytes(Ed25519PrivateKeyParameters privateKey, byte[] payload)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, privateKey);
        signer.BlockUpdate(payload, 0, payload.Length);
        return signer.GenerateSignature();
    }
}
