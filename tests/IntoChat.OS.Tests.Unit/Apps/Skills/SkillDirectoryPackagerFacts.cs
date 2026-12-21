using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.Treg;

namespace IntoChat.OS.Tests.Unit.Apps.Skills;

public sealed class SkillDirectoryPackagerFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AuthorFromDirectoryAsync_PacksAndSignsCanonicalRemoveBackgroundBundle()
    {
        var skillsDir = FindRemoveBackgroundSkillDir();
        var authored = await AppAuthoringService.AuthorFromDirectoryAsync(skillsDir, ct: Ct);

        Assert.Equal(AuthoredCapabilityKind.Skill, authored.Kind);
        Assert.NotNull(authored.Skill);
        var bundle = authored.Skill!;
        Assert.Equal("intochat/remove-background", bundle.Manifest.SkillId);
        Assert.True(bundle.Manifest.TotalSizeBytes > 0 && bundle.Manifest.TotalSizeBytes <= SkillBundle.MaxBundleBytes);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var err), err);
        Assert.NotEmpty(bundle.Scripts);
        Assert.NotEmpty(bundle.FeatureFiles);
        Assert.Single(bundle.CompiledHeads);
        Assert.Equal("photocraft.remove-bg.strategy", bundle.CompiledHeads[0].Domain);

        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
        Assert.True(scan.Passed, string.Join("; ", scan.Findings));
    }

    [Fact]
    public async Task PackDirectory_RejectsTraversalMissingScriptsAndOversizedBundles()
    {
        var tempDir = Directory.CreateTempSubdirectory("skill-packager-guards-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(tempDir, "skill.json"), "{\"skillId\":\"local/empty-skill\"}", Ct);
            await Assert.ThrowsAsync<InvalidDataException>(() => SkillDirectoryPackager.PackDirectoryAsync(tempDir, ct: Ct));

            var scriptsDir = Path.Combine(tempDir, "scripts");
            Directory.CreateDirectory(scriptsDir);
            await File.WriteAllTextAsync(Path.Combine(scriptsDir, "run.cs"), "public sealed class Run {}", Ct);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "skill.json"), "{\"skillId\":\"../escape\"}", Ct);
            await Assert.ThrowsAsync<InvalidDataException>(() => SkillDirectoryPackager.PackDirectoryAsync(tempDir, ct: Ct));

            await File.WriteAllTextAsync(Path.Combine(tempDir, "skill.json"), "{\"skillId\":\"local/oversized\",\"publisher\":\"bad/..\"}", Ct);
            await Assert.ThrowsAsync<InvalidDataException>(() => SkillDirectoryPackager.PackDirectoryAsync(tempDir, ct: Ct));

            await File.WriteAllTextAsync(Path.Combine(tempDir, "skill.json"), "{\"skillId\":\"local/oversized\"}", Ct);
            await File.WriteAllTextAsync(Path.Combine(scriptsDir, "run.cs"), new string('a', SkillBundle.MaxBundleBytes + 128), Ct);
            await Assert.ThrowsAsync<InvalidDataException>(() => SkillDirectoryPackager.PackDirectoryAsync(tempDir, ct: Ct));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string FindRemoveBackgroundSkillDir()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "skills", "intochat", "remove-background");
            if (Directory.Exists(candidate)) { return candidate; }
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate skills/intochat/remove-background.");
    }
}
