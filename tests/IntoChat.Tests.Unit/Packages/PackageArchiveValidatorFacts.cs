using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Packages;
using Org.BouncyCastle.Crypto.Parameters;

namespace IntoChat.Tests.Unit.Packages;

public sealed class PackageArchiveValidatorFacts
{
    private static (byte[] PrivateSeed, string PublicKeyBase64) CreateKeyPair()
    {
        var seed = RandomNumberGenerator.GetBytes(32);
        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        var pub = priv.GeneratePublicKey().GetEncoded();
        return (seed, Convert.ToBase64String(pub));
    }

    private static byte[] BuildZip(params (string EntryName, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var stream = entry.Open();
                stream.Write(content);
            }
        }

        return ms.ToArray();
    }

    [Fact]
    public void ZipSlip_traversal_entry_is_rejected()
    {
        var zipBytes = BuildZip(("../escape.txt", Encoding.UTF8.GetBytes("pwned")));
        var result = PackageArchiveValidator.ValidateArchive(zipBytes);
        Assert.False(result.IsValid);
        Assert.Contains("ZipSlip", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Signed_valid_package_passes_and_tampered_signature_fails()
    {
        var (seed, pubBase64) = CreateKeyPair();
        var unsigned = new PackageManifest(
            SchemaVersion: PackageManifest.CurrentSchemaVersion,
            Id: "acme.clean-skill",
            Kind: PackageKind.SkillSet,
            Version: "1.0.0",
            Publisher: new PackagePublisher("acme", pubBase64, ""),
            Requirements: new PackageRequirements(SemanticTypes: ["ai.chat"]));

        var sig = PackageArchiveValidator.SignManifest(unsigned, seed);
        var signed = unsigned with { Publisher = unsigned.Publisher with { Signature = sig } };
        var signedJson = JsonSerializer.SerializeToUtf8Bytes(signed, PackageJsonContext.Default.PackageManifest);

        var okResult = PackageArchiveValidator.ValidateArchive(BuildZip((PackageManifest.ManifestFileName, signedJson)));
        Assert.True(okResult.IsValid, okResult.Error);
        Assert.True(okResult.RequiresConsent);

        var tampered = signed with { Version = "9.9.9" };
        var tamperedJson = JsonSerializer.SerializeToUtf8Bytes(tampered, PackageJsonContext.Default.PackageManifest);
        var badResult = PackageArchiveValidator.ValidateArchive(BuildZip((PackageManifest.ManifestFileName, tamperedJson)));
        Assert.False(badResult.IsValid);
        Assert.Contains("Ed25519", badResult.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Vault_or_pii_secret_in_manifest_is_blocked()
    {
        var (seed, pubBase64) = CreateKeyPair();
        var unsigned = new PackageManifest(
            SchemaVersion: PackageManifest.CurrentSchemaVersion,
            Id: "acme.leaky-pkg",
            Kind: PackageKind.AgentApp,
            Version: "1.0.0",
            Publisher: new PackagePublisher("acme", pubBase64, ""),
            Description: "Leaked key sk-ant-api03-1234567890abcdefghijklmnopqrstuvwxyz");

        var sig = PackageArchiveValidator.SignManifest(unsigned, seed);
        var signed = unsigned with { Publisher = unsigned.Publisher with { Signature = sig } };
        var signedJson = JsonSerializer.SerializeToUtf8Bytes(signed, PackageJsonContext.Default.PackageManifest);

        var result = PackageArchiveValidator.ValidateArchive(BuildZip((PackageManifest.ManifestFileName, signedJson)));
        Assert.False(result.IsValid);
        Assert.Contains("Vault/PII", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Oversized_sandbox_assembly_exceeding_1_mib_is_rejected()
    {
        var (seed, pubBase64) = CreateKeyPair();
        var unsigned = new PackageManifest(
            SchemaVersion: PackageManifest.CurrentSchemaVersion,
            Id: "acme.big-tool",
            Kind: PackageKind.SandboxTool,
            Version: "1.0.0",
            Publisher: new PackagePublisher("acme", pubBase64, ""),
            Contents: new PackageContents(SandboxAssembly: "tools/big.dll"));

        var sig = PackageArchiveValidator.SignManifest(unsigned, seed);
        var signed = unsigned with { Publisher = unsigned.Publisher with { Signature = sig } };
        var signedJson = JsonSerializer.SerializeToUtf8Bytes(signed, PackageJsonContext.Default.PackageManifest);
        var hugePe = new byte[IntoChat.Provisioning.Sandbox.PeAssemblyVerifier.MaxAssemblyBytes + 1];

        var result = PackageArchiveValidator.ValidateArchive(BuildZip(
            (PackageManifest.ManifestFileName, signedJson),
            ("tools/big.dll", hugePe)));

        Assert.False(result.IsValid);
        Assert.Contains("PE ceiling", result.Error!, StringComparison.OrdinalIgnoreCase);
    }
}
