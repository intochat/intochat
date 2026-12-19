using System.Diagnostics;
using System.Globalization;
using System.Text;
using DigitalBrain.Testing;

namespace DigitalBrain.Templates.Tests.Integration;

public sealed class TemplateInstanceFacts
{
    private static readonly string[] Packed =
    [
        "DigitalBrain",
        "DigitalBrain.Runtime.Synapses",
        "DigitalBrain.Simulation",
        "DigitalBrain.Testing",
        "DigitalBrain.Testing.Silo",
        "DigitalBrain.Runtime.Orleans",
        "DigitalBrain.Identity.Local",
    ];

    [Theory]
    [InlineData("digitalbrain-app", "Notes", null, "notes")]
    [InlineData("digitalbrain-app", "Foo.Bar", "acme.foo-bar", "acme.foo-bar")]
    public async Task An_instance_builds_with_warnings_as_errors_and_passes_its_baseline(string shortName, string name, string? appId, string expectedId)
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Root();
        using var workDir = new TempDirectory("db-app-template-");
        var work = workDir.Path;
        var (feed, version) = await Packages(root, work, ct);
        var hive = Path.Combine(work, "hive");
        await Dotnet(work, work, null, ["new", "install", Path.Combine(root, "templates", "DigitalBrain.Templates", "content", "digitalbrain-app"), "--debug:custom-hive", hive], ct);

        var app = Path.Combine(work, name);
        string[] create = ["new", shortName, "-n", name, "-o", app, "--DigitalBrainVersion", version, "--debug:custom-hive", hive];
        await Dotnet(work, work, null, appId is null ? create : [.. create, "--AppId", appId], ct);
        await VerifyAppScaffoldAndTestsAsync(app, work, name, expectedId, feed, ct);
    }

    private static async Task VerifyAppScaffoldAndTestsAsync(string app, string work, string name, string expectedId, string feed, CancellationToken ct)
    {
        var source = Path.Combine(app, name, name + ".cs");
        Assert.True(File.Exists(source), name + ".cs");
        Assert.True(File.Exists(Path.Combine(app, name, name + ".spec.md")), name + ".spec.md");
        Assert.True(File.Exists(Path.Combine(app, name, "views", ".gitkeep")), "views/.gitkeep");
        Assert.True(File.Exists(Path.Combine(app, name + ".Tests.Unit", name + "Facts.cs")), name + "Facts.cs");
        Assert.True(File.Exists(Path.Combine(app, name + ".Tests.Integration", name + "RuntimeFacts.cs")), name + "RuntimeFacts.cs");
        Assert.Contains($"[Neuron(\"app.{expectedId}\")]", await File.ReadAllTextAsync(source, ct), StringComparison.Ordinal);

        await File.WriteAllTextAsync(Path.Combine(app, "nuget.config"), Config(feed), ct);
        var packages = Path.Combine(work, "packages");
        await Dotnet(app, work, packages, ["build", name + ".slnx", "-c", "Release", "-warnaserror", "--disable-build-servers"], ct);
        var test = await Dotnet(app, work, packages, ["test", "--project", Path.Combine(name + ".Tests.Unit", name + ".Tests.Unit.csproj"), "-c", "Release", "--no-build"], ct);
        Assert.Contains("succeeded: 4", test, StringComparison.Ordinal);
        Assert.Contains("failed: 0", test, StringComparison.Ordinal);
        var integrationTest = await Dotnet(app, work, packages, ["test", "--project", Path.Combine(name + ".Tests.Integration", name + ".Tests.Integration.csproj"), "-c", "Release", "--no-build"], ct);
        Assert.Contains("succeeded: 2", integrationTest, StringComparison.Ordinal);
        Assert.Contains("failed: 0", integrationTest, StringComparison.Ordinal);

        var code = await File.ReadAllTextAsync(source, ct);
        var at = code.LastIndexOf("=>", StringComparison.Ordinal);
        await File.WriteAllTextAsync(source, code[..at] + "{ try { } catch { } return Task.CompletedTask; }\n" + code[(code.IndexOf(';', at) + 1)..], ct);
        var probe = await Dotnet(app, work, packages, ["build", Path.Combine(name, name + ".csproj"), "-c", "Release", "--disable-build-servers"], ct, expectSuccess: false);
        Assert.Contains("DB0022", probe, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("digitalbrain-module")]
    public async Task A_module_instance_builds_with_warnings_as_errors_and_passes_its_tests(string shortName)
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Root();
        using var workDir = new TempDirectory("db-module-template-");
        var work = workDir.Path;
        var (feed, version) = await Packages(root, work, ct);
        var hive = Path.Combine(work, "hive");
        await Dotnet(work, work, null, ["new", "install", Path.Combine(root, "templates", "DigitalBrain.Templates", "content", "digitalbrain-module"), "--debug:custom-hive", hive], ct);

        const string name = "Weather";
        var module = Path.Combine(work, name);
        await Dotnet(work, work, null, ["new", shortName, "-n", name, "-o", module, "--ModuleId", "acme.weather", "--DigitalBrainVersion", version, "--debug:custom-hive", hive], ct);
        Assert.True(File.Exists(Path.Combine(module, name, name + ".csproj")), name + ".csproj");

        await File.WriteAllTextAsync(Path.Combine(module, "nuget.config"), Config(feed), ct);
        var packages = Path.Combine(work, "packages");
        var tests = Path.Combine(module, "tests", name + ".Tests.Unit", name + ".Tests.Unit.csproj");
        await Dotnet(module, work, packages, ["build", tests, "-c", "Release", "-warnaserror", "--disable-build-servers"], ct);
        var run = await Dotnet(module, work, packages, ["test", "--project", tests, "-c", "Release", "--no-build"], ct);
        Assert.Contains("failed: 0", run, StringComparison.Ordinal);
    }

    private static async Task<(string Feed, string Version)> Packages(string root, string work, CancellationToken ct)
    {
        if (Environment.GetEnvironmentVariable("DIGITALBRAIN_TEMPLATE_PACKAGES") is { Length: > 0 } given)
        {
            const string prefix = "DigitalBrain.Testing.";
            var testing = Directory.GetFiles(given, prefix + "*.nupkg")
                .Where(path => !path.EndsWith(".snupkg", StringComparison.Ordinal)
                    && Path.GetFileName(path) is { } fileName
                    && fileName.Length > prefix.Length
                    && char.IsAsciiDigit(fileName[prefix.Length]))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                ?? throw new InvalidOperationException($"No DigitalBrain.Testing package in {given}.");
            return (Path.GetFullPath(given), Path.GetFileNameWithoutExtension(testing)[prefix.Length..]);
        }
        var suffix = "templatetest." + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var feed = Path.Combine(work, "feed");
        var artifacts = Path.Combine(work, "artifacts");
        await Dotnet(root, work, null, ["restore", Path.Combine(root, "src", "DigitalBrain.Analyzers.CodeFixes", "DigitalBrain.Analyzers.CodeFixes.csproj"),
            "--artifacts-path", artifacts, "--disable-build-servers"], ct);
        const string BaseVersion = "0.0.0";
        foreach (var id in Packed)
        {
            await Dotnet(root, work, null, ["pack", Path.Combine(root, "src", id, id + ".csproj"), "-c", "Release", "-o", feed,
                "--artifacts-path", artifacts, "-p:VersionPrefix=" + BaseVersion, "-p:VersionSuffix=" + suffix, "-p:IncludeSymbols=false", "--disable-build-servers"], ct);
        }
        return (feed, BaseVersion + "-" + suffix);
    }

    private static string Config(string feed)
    {
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } set
            ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="local" value="{feed}" />
                <add key="cache" value="{cache}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="local">
                  <package pattern="DigitalBrain*" />
                </packageSource>
                <packageSource key="cache">
                  <package pattern="*" />
                </packageSource>
                <packageSource key="nuget.org">
                  <package pattern="*" />
                </packageSource>
              </packageSourceMapping>
            </configuration>
            """;
    }

    private static async Task<string> Dotnet(string directory, string workRoot, string? packages, string[] arguments, CancellationToken ct, bool expectSuccess = true)
    {
        var childTemp = Path.Combine(workRoot, ".tmp");
        Directory.CreateDirectory(childTemp);
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments) { start.ArgumentList.Add(argument); }
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        start.Environment["TEMP"] = childTemp;
        start.Environment["TMP"] = childTemp;
        foreach (var name in new[] { "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "DOTNET_HOST_PATH", "TESTINGPLATFORM_DOTNETTEST_EXECUTIONID" })
        {
            start.Environment.Remove(name);
        }
        if (packages is not null) { start.Environment["NUGET_PACKAGES"] = packages; }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var output = new StringBuilder().Append(await stdout).Append(await stderr).ToString();
        Assert.True(process.ExitCode == 0 == expectSuccess, $"dotnet {string.Join(' ', arguments)} exited {process.ExitCode} (expected {(expectSuccess ? "success" : "failure")}) in {directory}:\n{output}");
        return output;
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DigitalBrain.slnx"))) { return directory.FullName; }
            var framework = Path.Combine(directory.FullName, "framework");
            if (File.Exists(Path.Combine(framework, "DigitalBrain.slnx"))) { return framework; }
        }
        throw new InvalidOperationException("DigitalBrain.slnx not found above " + AppContext.BaseDirectory);
    }
}
