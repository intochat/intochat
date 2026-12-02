using System.IO.Compression;
using System.Text;
using DigitalBrain.Units;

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
        var studio = new RecordingSynapseStudio();

        try
        {
            // 1. Import from sample folder
            var folderImport = await AppPackageArchive.ImportFromDirectoryAsync(helloDir, studio, ct: Ct);
            Assert.True(folderImport.Succeeded, string.Join("\n", folderImport.Errors));
            Assert.Equal("helloworld", folderImport.Alias);
            Assert.NotNull(folderImport.Skill);
            Assert.Equal("Hello World", folderImport.Skill!.Title);
            Assert.Equal(1, studio.DeployCount);
            Assert.Equal(
                ["HelloWorld.cs", "SKILL.md", "scenarios.json", "spec.md"],
                folderImport.Files.Keys.Order(StringComparer.Ordinal).ToArray());

            // 2. Export deployed unit to ZIP archive via ISynapseStudio
            var zipBytes = await AppPackageArchive.ExportZipAsync("helloworld", studio, Ct);
            Assert.NotEmpty(zipBytes);

            // 3. Re-import ZIP into a fresh studio and verify identical files + deployment
            var freshStudio = new RecordingSynapseStudio();
            var zipImport = await AppPackageArchive.ImportZipAsync(zipBytes, freshStudio, ct: Ct);
            Assert.True(zipImport.Succeeded, string.Join("\n", zipImport.Errors));
            Assert.Equal("helloworld", zipImport.Alias);
            Assert.Equal(1, freshStudio.DeployCount);
            foreach (var (name, expectedContent) in folderImport.Files)
            {
                Assert.Equal(expectedContent, zipImport.Files[name]);
            }

            // 4. Export to a temporary directory and re-import
            var tempDir = Path.Combine(Path.GetTempPath(), "intochat-pkg-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                await AppPackageArchive.ExportToDirectoryAsync("helloworld", tempDir, freshStudio, Ct);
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
        var studio = new RecordingSynapseStudio();

        // 1. ZipSlip path traversal entry rejected
        var zipSlipBytes = BuildRawZip(("../evil.cs", "// traversal"));
        var zipSlipResult = await AppPackageArchive.ImportZipAsync(zipSlipBytes, studio, ct: Ct);
        Assert.False(zipSlipResult.Succeeded);
        Assert.Equal(0, studio.DeployCount);

        // 2. Disallowed executable file rejected
        var exeZipBytes = BuildRawZip(("payload.exe", "MZ"), ("Unit.cs", "[DigitalBrain.State(\"bad\")] public record S;"));
        var exeResult = await AppPackageArchive.ImportZipAsync(exeZipBytes, studio, ct: Ct);
        Assert.False(exeResult.Succeeded);
        Assert.Equal(0, studio.DeployCount);

        // 3. C# without [State] rejected before deploy
        var missingStateZip = BuildRawZip(("Broken.cs", "public sealed record BrokenState;"));
        var missingStateResult = await AppPackageArchive.ImportZipAsync(missingStateZip, studio, ct: Ct);
        Assert.False(missingStateResult.Succeeded);
        Assert.NotEmpty(missingStateResult.Errors);
        Assert.Equal(0, studio.DeployCount);

        // 4. Studio deploy failure propagated cleanly
        studio.NextError = "wrong-expectation";
        var redScenarioZip = AppPackageArchive.ExportZip("helloworld", new Dictionary<string, string>
        {
            ["HelloWorld.cs"] = "using DigitalBrain; [State(\"helloworld\")] public sealed record HelloWorldState(int Clicks = 0);",
        });
        var redResult = await AppPackageArchive.ImportZipAsync(redScenarioZip, studio, ct: Ct);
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

    private sealed class RecordingSynapseStudio : ISynapseStudio
    {
        private readonly Dictionary<string, Dictionary<string, string>> _sources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, string>> _sidecars = new(StringComparer.Ordinal);

        public int DeployCount { get; private set; }
        public string? NextError { get; set; }

        public Task<InoToolResult> Check(string source) => Task.FromResult(new InoToolResult("ok"));

        public Task<InoToolResult> Deploy(string alias, string source)
            => Task.FromResult(new InoToolResult("deployed"));

        public Task<UnitDeployResult> DeployFiles(string alias, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> bindings)
        {
            if (NextError is { } err)
            {
                NextError = null;
                return Task.FromResult(new UnitDeployResult(false, err, DeployStatus.Refused, null, new Dictionary<string, DigitalBrain.Units.InstallOutcome>()));
            }
            DeployCount++;
            var code = files
                .Where(static kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static kv => kv.Key, static kv => kv.Value, StringComparer.Ordinal);
            _sources[alias] = new Dictionary<string, string>(code, StringComparer.Ordinal);
            _sidecars[alias] = files.Where(kv => !code.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            return Task.FromResult(new UnitDeployResult(
                true,
                $"{alias} deployed",
                DeployStatus.Deployed,
                "hash-1",
                new Dictionary<string, DigitalBrain.Units.InstallOutcome> { [alias] = new(DigitalBrain.Units.InstallStatus.Unchanged, "", null) }));
        }

        public Task<InoToolResult> Retire(string alias) => Task.FromResult(new InoToolResult("retired"));

        public Task<DeployedSource[]> List() => Task.FromResult(
            _sources.Keys.Select(a => new DeployedSource(a, "hash-1", [a], DeployStatus.Deployed, null, DateTimeOffset.UtcNow, null)).ToArray());

        public Task<Dictionary<string, string>> Sidecars(string alias)
            => Task.FromResult(_sidecars.TryGetValue(alias, out var s) ? new Dictionary<string, string>(s) : []);

        public Task<Dictionary<string, string>> SourceFiles(string alias)
            => Task.FromResult(_sources.TryGetValue(alias, out var c) ? new Dictionary<string, string>(c) : []);

        public Task<InoToolResult> Failures(string alias) => Task.FromResult(new InoToolResult("none"));
    }
}
