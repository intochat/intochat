using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Packages;

public sealed class AppPackageArchiveFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string CreateSampleHelloWorldFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "intochat-hello-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "HelloWorld.cs"), """
            using DigitalBrain;
            [State("helloworld")]
            public sealed record HelloWorldState(int Clicks = 0);
            """);
        File.WriteAllText(Path.Combine(dir, "SKILL.md"), "# Hello World\nSample portable unit skill.");
        File.WriteAllText(Path.Combine(dir, "scenarios.json"), "[]");
        File.WriteAllText(Path.Combine(dir, "spec.md"), "# Hello World Spec");
        return dir;
    }

    [Fact]
    public async Task ExportAndImportZipAndDirectoryRoundTripPreservesCodeScenariosSkillAndSpec()
    {
        var helloDir = CreateSampleHelloWorldFolder();
        var host = new RecordingBehaviorHost();

        try
        {
            // 1. Import from sample folder
            var folderImport = await AppPackageArchive.ImportFromDirectoryAsync(helloDir, host, ct: Ct);
            Assert.True(folderImport.Succeeded, string.Join("\n", folderImport.Errors));
            Assert.Equal("helloworld", folderImport.Alias);
            Assert.Equal("Hello World", folderImport.SkillTitle);
            Assert.Equal(1, host.MountCount);
            Assert.Equal(
                ["HelloWorld.cs", "SKILL.md", "scenarios.json", "spec.md"],
                folderImport.Files.Keys.Order(StringComparer.Ordinal).ToArray());

            // 2. Export files to ZIP archive
            var zipBytes = AppPackageArchive.ExportZip("helloworld", folderImport.Files);
            Assert.NotEmpty(zipBytes);

            // 3. Re-import ZIP into a fresh host and verify identical files + mount
            var freshHost = new RecordingBehaviorHost();
            var zipImport = await AppPackageArchive.ImportZipAsync(zipBytes, freshHost, ct: Ct);
            Assert.True(zipImport.Succeeded, string.Join("\n", zipImport.Errors));
            Assert.Equal("helloworld", zipImport.Alias);
            Assert.Equal(1, freshHost.MountCount);
            foreach (var (name, expectedContent) in folderImport.Files)
            {
                Assert.Equal(expectedContent, zipImport.Files[name]);
            }

            // 4. Export to a temporary directory and re-import
            var tempDir = Path.Combine(Path.GetTempPath(), "intochat-pkg-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                await AppPackageArchive.ExportToDirectoryAsync("helloworld", tempDir, zipImport.Files, Ct);
                Assert.True(File.Exists(Path.Combine(tempDir, "HelloWorld.cs")));
                Assert.True(File.Exists(Path.Combine(tempDir, "scenarios.json")));
                Assert.True(File.Exists(Path.Combine(tempDir, "SKILL.md")));
                Assert.True(File.Exists(Path.Combine(tempDir, "spec.md")));

                var reimported = await AppPackageArchive.ImportFromDirectoryAsync(tempDir, ct: Ct);
                Assert.True(reimported.Succeeded, string.Join("\n", reimported.Errors));
                Assert.Equal("helloworld", reimported.Alias);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(helloDir))
            {
                Directory.Delete(helloDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ImportRejectsZipSlipDisallowedFilesMissingStateAndFailedDeploy()
    {
        var host = new RecordingBehaviorHost();

        // 1. ZipSlip path traversal entry rejected
        var zipSlipBytes = BuildRawZip(("../evil.cs", "// traversal"));
        var zipSlipResult = await AppPackageArchive.ImportZipAsync(zipSlipBytes, host, ct: Ct);
        Assert.False(zipSlipResult.Succeeded);
        Assert.Equal(0, host.MountCount);

        // 2. Disallowed executable file rejected
        var exeZipBytes = BuildRawZip(("payload.exe", "MZ"), ("Unit.cs", "[DigitalBrain.State(\"bad\")] public record S;"));
        var exeResult = await AppPackageArchive.ImportZipAsync(exeZipBytes, host, ct: Ct);
        Assert.False(exeResult.Succeeded);
        Assert.Equal(0, host.MountCount);

        // 3. C# without [State] rejected before deploy
        var missingStateZip = BuildRawZip(("Broken.cs", "public sealed record BrokenState;"));
        var missingStateResult = await AppPackageArchive.ImportZipAsync(missingStateZip, host, ct: Ct);
        Assert.False(missingStateResult.Succeeded);
        Assert.NotEmpty(missingStateResult.Errors);
        Assert.Equal(0, host.MountCount);

        // 4. Mount failure propagated cleanly
        host.NextError = "wrong-expectation";
        var redScenarioZip = AppPackageArchive.ExportZip("helloworld", new Dictionary<string, string>
        {
            ["HelloWorld.cs"] = "using DigitalBrain; [State(\"helloworld\")] public sealed record HelloWorldState(int Clicks = 0);",
        });
        var redResult = await AppPackageArchive.ImportZipAsync(redScenarioZip, host, ct: Ct);
        Assert.False(redResult.Succeeded);
        Assert.Contains(redResult.Errors, e => e.Contains("wrong-expectation", StringComparison.Ordinal));
    }

    private static byte[] BuildRawZip(params (string EntryName, string Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = zip.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }
        return ms.ToArray();
    }

    private sealed class RecordingBehaviorHost : IBehaviorHost
    {
        private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);

        public int MountCount { get; private set; }
        public string? NextError { get; set; }

        private static string Sha256Of(string source)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

        public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
            => Task.FromResult(new BehaviorCapabilities(scriptId, Sha256Of(csharpSource), [], [], [], true, []));

        public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
        {
            if (NextError is { } err)
            {
                NextError = null;
                return Task.FromResult(new BehaviorMountResult(false, null, [err]));
            }

            MountCount++;
            _sources[scriptId] = csharpSource;
            var manifest = new BehaviorScriptManifest(scriptId, Sha256Of(csharpSource), [], [], BehaviorMountStatus.Mounted, [], experienceId);
            return Task.FromResult(new BehaviorMountResult(true, manifest, []));
        }

        public Task<bool> Unmount(string scriptId, CancellationToken ct = default)
            => Task.FromResult(_sources.Remove(scriptId));

        public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
            => Task.FromResult(_sources.Select(kv => new BehaviorScriptManifest(kv.Key, Sha256Of(kv.Value), [], [], BehaviorMountStatus.Mounted, [])).ToArray());
    }
}
