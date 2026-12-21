using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Tests.Unit.Apps.Marketplace;

public sealed class IntoChatSkillCliFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PackVerifyAndPublishDryRunRoundTripShippedSkillAndRejectTampering()
    {
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.OS.Apps.Skills.ShippedSkillCatalog).Assembly.ManifestModule.ModuleHandle);
        var tempDir = Directory.CreateTempSubdirectory("intochat-skill-cli-");
        try
        {
            var outFile = Path.Combine(tempDir.FullName, "codebase-guardian.intochatskill");
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // 1. Pack shipped skill with explicit version override (re-signs Ed25519 + recomputes digest)
            var packExit = await SkillCliBootstrap.RunAsync(
                ["pack", "intochat/codebase-guardian", "--version", "1.2.3", "--output", outFile],
                stdout,
                stderr,
                ct: Ct);
            Assert.Equal(0, packExit);
            Assert.True(File.Exists(outFile));
            Assert.Contains("Packed SkillBundle: intochat/codebase-guardian v1.2.3", stdout.ToString(), StringComparison.Ordinal);

            // 2. Verify succeeds on packed bundle
            stdout = new StringWriter();
            stderr = new StringWriter();
            var verifyExit = await SkillCliBootstrap.RunAsync(["verify", outFile], stdout, stderr, ct: Ct);
            Assert.Equal(0, verifyExit);
            Assert.Contains("Verified SkillBundle: intochat/codebase-guardian v1.2.3 (ed25519-verified)", stdout.ToString(), StringComparison.Ordinal);

            // 3. Dry-run publish without --url validates and exits 0
            stdout = new StringWriter();
            stderr = new StringWriter();
            var dryPublishExit = await SkillCliBootstrap.RunAsync(["publish", outFile], stdout, stderr, ct: Ct);
            Assert.Equal(0, dryPublishExit);
            Assert.Contains("Dry-run validated", stdout.ToString(), StringComparison.Ordinal);

            // 4. Online publish posts raw SkillBundle UTF-8 JSON to /api/marketplace/skills with Bearer token
            string? postedUrl = null;
            string? postedBody = null;
            string? postedBearer = null;
            stdout = new StringWriter();
            stderr = new StringWriter();
            var livePublishExit = await SkillCliBootstrap.RunAsync(
                ["publish", outFile, "--url", "http://127.0.0.1:5080", "--token", "dev-token"],
                stdout,
                stderr,
                httpPost: (url, body, bearer, _) =>
                {
                    postedUrl = url;
                    postedBody = Encoding.UTF8.GetString(body);
                    postedBearer = bearer;
                    return Task.FromResult((200, "{}"));
                },
                ct: Ct);
            Assert.Equal(0, livePublishExit);
            Assert.Equal("http://127.0.0.1:5080/api/marketplace/skills", postedUrl);
            Assert.Equal("dev-token", postedBearer);
            Assert.NotNull(postedBody);
            var uploaded = JsonSerializer.Deserialize(postedBody, MarketplaceContractsJson.Default.SkillBundle);
            Assert.NotNull(uploaded);
            Assert.Equal("intochat/codebase-guardian", uploaded.Manifest.SkillId);
            Assert.Equal("1.2.3", uploaded.Manifest.Version);

            // 5. Tampering with bundle payload causes verify & publish to fail closed with non-zero exit
            var raw = await File.ReadAllBytesAsync(outFile, Ct);
            var parsed = JsonSerializer.Deserialize(raw, MarketplaceContractsJson.Default.SkillBundle)!;
            var tampered = parsed with
            {
                Manifest = parsed.Manifest with { Title = "Tampered Skill Title" },
            };
            var tamperedPath = Path.Combine(tempDir.FullName, "tampered.intochatskill");
            await File.WriteAllBytesAsync(
                tamperedPath,
                JsonSerializer.SerializeToUtf8Bytes(tampered, MarketplaceContractsJson.Default.SkillBundle),
                Ct);

            stdout = new StringWriter();
            stderr = new StringWriter();
            var tamperedVerifyExit = await SkillCliBootstrap.RunAsync(["verify", tamperedPath], stdout, stderr, ct: Ct);
            Assert.Equal(1, tamperedVerifyExit);
            Assert.Contains("mismatch", stderr.ToString(), StringComparison.OrdinalIgnoreCase);

            stdout = new StringWriter();
            stderr = new StringWriter();
            var tamperedPublishExit = await SkillCliBootstrap.RunAsync(
                ["publish", tamperedPath, "--url", "http://127.0.0.1:5080"],
                stdout,
                stderr,
                httpPost: (_, _, _, _) => throw new InvalidOperationException("Must not call HTTP when verification fails."),
                ct: Ct);
            Assert.Equal(1, tamperedPublishExit);
        }
        finally
        {
            Directory.Delete(tempDir.FullName, recursive: true);
        }
    }
}
