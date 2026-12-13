using System.Xml.Linq;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The harness is DigitalBrain.Testing (and the unpackable silo host beside it). A test reaches a brain
// through that harness and becomes a caller through the capability caller, never by stamping one itself.
public sealed class TestingPackageFacts
{
    [Fact]
    public void ProductionProjectsReferenceZeroTestFrameworksOrTestingHarnessesAndSandboxOwnsSimulation()
    {
        var production = Repository.Projects.Values
            .Where(static p => !p.Name.Contains(".Tests", StringComparison.Ordinal) && !p.Name.Contains(".Testing", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(production);

        var offenders = new List<string>();
        foreach (var project in production)
        {
            var pkgs = Repository.PackageReferences(project.Path);
            var refs = Repository.References(project.Path);
            offenders.AddRange(pkgs
                .Where(static pkg => pkg.Contains("xunit", StringComparison.OrdinalIgnoreCase)
                    || pkg.Contains("ArchUnitNET", StringComparison.OrdinalIgnoreCase)
                    || pkg is "DigitalBrain.Testing" or "DigitalBrain.Testing.Silo" or "Microsoft.Orleans.TestingHost")
                .Select(pkg => $"{project.Name} -> PackageReference {pkg}"));
            offenders.AddRange(refs
                .Where(static r => r is "DigitalBrain.Testing" or "DigitalBrain.Testing.Silo" or "Microsoft.Orleans.TestingHost")
                .Select(r => $"{project.Name} -> ProjectReference {r}"));
        }
        Assert.True(offenders.Count == 0, "Production projects must not reference test frameworks or testing harnesses:\n" + string.Join('\n', offenders));

        var sandboxRefs = Repository.References(Repository.ProjectNamed("IntoChat.OS.Sandbox").Path).ToArray();
        Assert.Contains("DigitalBrain.Simulation", sandboxRefs);

        var workspaceRefs = Repository.References(Repository.ProjectNamed("IntoChat.OS.Modules.Workspace").Path).ToArray();
        Assert.DoesNotContain("DigitalBrain.Simulation", workspaceRefs);

        var kernelRefs = Repository.References(Repository.ProjectNamed("IntoChat.OS.Kernel").Path).ToArray();
        Assert.DoesNotContain("DigitalBrain.Simulation", kernelRefs);

        var simAssembly = typeof(DigitalBrain.Testing.TestOS).Assembly;
        var simRefs = simAssembly.GetReferencedAssemblies();
        Assert.DoesNotContain(simRefs, static a => a.Name?.Contains("xunit", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain(simRefs, static a => a.Name?.Contains("Orleans", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public void NoTestProjectReferencesTheOrleansTestingHost()
    {
        var offenders = Repository.TestProjects()
            .Where(project => Repository.PackageReferences(project.Path).Contains("Microsoft.Orleans.TestingHost", StringComparer.Ordinal))
            .Select(project => project.Name)
            .ToArray();
        Assert.True(offenders.Length == 0, "Tests boot a brain through DigitalBrain.Testing, not Orleans.TestingHost: " + string.Join(", ", offenders));
    }

    [Fact]
    public void PackableTestingProjectsReferenceNoPlatformInternalsOsOrAppHost()
    {
        if (!Directory.Exists(Repository.FrameworkRoot)) { return; }
        foreach (var name in new[] { "DigitalBrain.Testing", "DigitalBrain.Testing.Bdd", "DigitalBrain.Testing.Silo" })
        {
            var forbidden = Repository.References(FrameworkProject(name))
                .Where(reference => reference is "IntoChat.OS.Kernel" or "IntoChat.OS.AppHost"
                    || reference.StartsWith("IntoChat.OS.Modules.", StringComparison.Ordinal))
                .ToArray();
            Assert.True(forbidden.Length == 0, $"{name} ships to consumers and references {string.Join(", ", forbidden)}.");
        }
    }

    [Fact]
    public void NoTestOutsideTheHarnessStampsACallerByHand()
    {
        // Concatenated so this file never matches its own rule.
        var stamp = "CallerContextStamper" + ".Stamp(";
        var allowed = new Dictionary<string, string>(StringComparer.Ordinal);
        var harness = FrameworkFolder("DigitalBrain.Testing");
        var stamping = Repository.TestProjects()
            .Where(project => project.Folder != harness)
            .SelectMany(project => Repository.SourceFiles(project.Directory, "*.cs")
                .Where(file => File.ReadAllText(file).Contains(stamp, StringComparison.Ordinal))
                .Select(file => (Project: project.Name, File: Path.GetFileName(file))))
            .ToArray();
        var offenders = stamping.Where(found => !allowed.ContainsKey(found.File)).Select(found => $"{found.Project}/{found.File}").ToArray();
        Assert.True(offenders.Length == 0, "Use Person.AsCaller(): " + string.Join(", ", offenders));
        var stale = allowed.Keys.Where(file => !stamping.Any(found => found.File == file)).ToArray();
        Assert.True(stale.Length == 0, "Allowed stamp files no longer stamp; remove: " + string.Join(", ", stale));
    }

    [Fact]
    public void OnlyTheOrleansModuleReferencesAzureStorageForOrleans()
    {
        // Silo hosts get Orleans' external systems from the orleans module. These are not OS silo hosts.
        var allowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["IntoChat.OS.Kernel"] = "the kernel silo host clustering through Azure table storage",
            ["IntoChat.OS.Modules.Microsoft.Orleans"] = "the module that owns Orleans' Azure storage",
            ["IntoChat.OS.Aspire.Client"] = "an Orleans client joining the cluster through Azure table clustering",
            ["DigitalBrain.Runtime.Orleans.Azure"] = "the runtime's Azure storage profile",
        };
        var offenders = Repository.Projects.Values
            .Where(project => !allowed.ContainsKey(project.Name))
            .SelectMany(project => Repository.PackageReferences(project.Path)
                .Where(package => package.StartsWith("Microsoft.Orleans.", StringComparison.Ordinal) && package.EndsWith(".AzureStorage", StringComparison.Ordinal))
                .Select(package => $"{project.Name} -> {package}"))
            .ToArray();
        Assert.True(offenders.Length == 0, "Orleans' Azure storage belongs to the orleans module: " + string.Join("; ", offenders));
    }

    private static string FrameworkProject(string name)
        => Path.GetFullPath(Path.Combine(Repository.FrameworkSourceRoot, name, name + ".csproj"));

    private static string FrameworkFolder(string _)
        => "/" + Repository.FrameworkDirectory + "/" + Repository.SourceFolder + "/";
}
