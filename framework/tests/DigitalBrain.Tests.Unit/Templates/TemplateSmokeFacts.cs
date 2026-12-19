using System.Diagnostics;
using DigitalBrain.Testing;

namespace DigitalBrain.Templates.Tests.Unit;

public sealed class TemplateSmokeFacts
{
    [Theory]
    [InlineData("SampleInTreeModule", "acme.sample", true)]
    [InlineData("SampleStandaloneModule", "acme.standalone", false)]
    public async Task DigitalBrainModuleTemplateScaffoldsExpectedFiles(string name, string moduleId, bool inTree)
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Root();
        using var workDir = new TempDirectory("db-template-unit-");
        var work = workDir.Path;
        var hive = Path.Combine(work, "hive");
        var templatePath = Path.Combine(root, "templates", "DigitalBrain.Templates", "content", "digitalbrain-module");
        await Dotnet(work, ["new", "install", templatePath, "--debug:custom-hive", hive], ct);

        var outDir = Path.Combine(work, name);
        await Dotnet(work, ["new", "digitalbrain-module", "-n", name, "-o", outDir, "--ModuleId", moduleId, "--inTree", inTree ? "true" : "false", "--debug:custom-hive", hive], ct);

        AssertModuleLayout(outDir, name, expectRepoConfigs: !inTree);
    }

    private static void AssertModuleLayout(string outDir, string name, bool expectRepoConfigs)
    {
        Assert.True(File.Exists(Path.Combine(outDir, name, name + ".csproj")), "Module .csproj should exist");
        Assert.True(File.Exists(Path.Combine(outDir, name, $"{name}Module.cs")), "Module class should exist");
        Assert.True(File.Exists(Path.Combine(outDir, name, "Contracts", $"I{name}.cs")), "Contracts interface should exist");
        Assert.True(File.Exists(Path.Combine(outDir, name, "src", "NoteNeuron.cs")), "Neuron should exist");
        Assert.True(File.Exists(Path.Combine(outDir, "tests", $"{name}.Tests.Unit", $"{name}.Tests.Unit.csproj")), "Unit test .csproj should exist");
        Assert.True(File.Exists(Path.Combine(outDir, "tests", $"{name}.Tests.Integration", $"{name}.Tests.Integration.csproj")), "Integration test .csproj should exist");
        Assert.True(File.Exists(Path.Combine(outDir, "README.md")), "README.md should exist");

        foreach (var file in new[] { "Directory.Build.props", "Directory.Packages.props", "global.json", "nuget.config" })
        {
            Assert.Equal(expectRepoConfigs, File.Exists(Path.Combine(outDir, file)));
        }
    }

    private static async Task<string> Dotnet(string directory, string[] arguments, CancellationToken ct)
    {
        var childTemp = Path.Combine(directory, ".tmp");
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
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var output = (await stdout) + (await stderr);
        Assert.True(process.ExitCode == 0, $"dotnet {string.Join(' ', arguments)} exited {process.ExitCode}:\n{output}");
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
