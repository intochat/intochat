using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The solution mirrors the disk. A project at src/A/B/<Name>/<Name>.csproj sits in the solution
// folder /A/B/ with the "IntoChat.OS." prefix dropped from each segment that carries it
// (src/IntoChat.OS.Aspire → /Aspire/, src/IntoChat.OS.Modules/AI → /Modules/AI/); a project
// directly under src has no folder. Module tests live under their module's tests/ directory and
// are grouped either with the module or in a /tests/ subfolder; ring tests sit beside their ring.
public sealed class RepositoryLayoutFacts
{
    private const string Prefix = "IntoChat.OS.";

    private static readonly Dictionary<string, string> RootNamespaces = new(StringComparer.Ordinal)
    {
        ["IntoChat.OS.Modules.Roslyn"] = "IntoChat.OS.Modules.Microsoft.Roslyn",
    };

    [Fact]
    public void EveryProjectHasOneSolutionEntryInItsPhysicalGroup()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entries = Repository.Solution.Descendants("Project").Where(entry => !Repository.IsFrameworkEntry(entry) && !Repository.IsFeatureEntry(entry)).ToArray();
        var paths = entries.Select(entry => entry.Attribute("Path")!.Value.Replace('\\', '/')).ToArray();
        Assert.Equal(paths.Length, paths.Distinct(comparer).Count());
        var disk = Repository.SourceFiles(Repository.SourceRoot, "*.csproj",
                path => !Repository.Relative(path).Split('/').Any(part => part is "framework" or "features" or "artifacts" or "templates"))
            .Select(Repository.Relative).Order().ToArray();
        Assert.True(disk.SequenceEqual(paths.Order(), comparer),
            "Solution entries differ from the projects on disk; fix with FIX_LAYOUT=1.\nOn disk only: "
            + string.Join(", ", disk.Except(paths, comparer)) + "\nIn the solution only: " + string.Join(", ", paths.Except(disk, comparer)));
        var sourceRoot = Repository.Relative(Repository.SourceRoot);
        var modulesRoot = Repository.Relative(Repository.ModulesRoot);
        var componentsRoot = Repository.Relative(Repository.ComponentsRoot);
        foreach (var entry in entries)
        {
            var path = entry.Attribute("Path")!.Value.Replace('\\', '/');
            var directory = Path.GetDirectoryName(path)!.Replace('\\', '/');
            var name = Path.GetFileNameWithoutExtension(path);
            var folderName = Path.GetFileName(directory);
            Assert.True(folderName == name
                    || name == Prefix + folderName
                    || name == "IntoChat.OS.Modules." + folderName
                    || (folderName == "Contracts" && name == "IntoChat.OS.Modules." + Path.GetFileName(Path.GetDirectoryName(directory)) + ".Contracts")
                    || (folderName == "Generators" && name == "IntoChat.OS.Modules." + Path.GetFileName(Path.GetDirectoryName(directory)) + ".Generators")
                    // A component: src/Components/<Name>/IntoChat.<Name>.csproj and <Name>/Contracts/IntoChat.<Name>.Contracts.csproj.
                    || (Path.GetDirectoryName(directory)!.Replace('\\', '/') == componentsRoot && name == "IntoChat." + folderName)
                    || (folderName == "Contracts" && Path.GetDirectoryName(Path.GetDirectoryName(directory))!.Replace('\\', '/') == componentsRoot
                        && name == "IntoChat." + Path.GetFileName(Path.GetDirectoryName(directory)) + ".Contracts"),
                $"{path} directory '{folderName}' is not the project name.");
            var group = directory[..directory.LastIndexOf('/')];
            var folder = entry.Parent!.Name.LocalName == "Folder" ? entry.Parent.Attribute("Name")!.Value : null;
            var expected = ExpectedFolders(group, sourceRoot);
            Assert.True(expected.Contains(folder, StringComparer.Ordinal),
                $"{path} sits in solution folder '{folder}', not where its directory puts it ({string.Join(" or ", expected.Select(f => f ?? "<root>"))}).");
            var isTest = name.EndsWith(".Tests", StringComparison.Ordinal) || name.Contains(".Tests.", StringComparison.Ordinal);
            if (isTest && directory.StartsWith(modulesRoot + "/", StringComparison.Ordinal))
            {
                Assert.True(Path.GetFileName(group) == "tests", $"Module test project {path} belongs under its module's tests/ directory.");
            }
            var project = XDocument.Load(Path.Combine(Repository.Root, path));
            foreach (var reference in project.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")!.Value;
                if (include.Contains('@', StringComparison.Ordinal))
                {
                    continue;
                }
                // The OS references its modules by glob; the catalog facts check that closure.
                if (include.Contains('*', StringComparison.Ordinal))
                {
                    continue;
                }
                Assert.True(File.Exists(Path.Combine(Repository.Root, directory, include.Replace('\\', '/'))), $"Broken project reference: {path} -> {include}");
            }
            foreach (var property in project.Descendants().Where(element => element.Name.LocalName is "RootNamespace" or "AssemblyName" or "PackageId"))
            {
                // A component's package ids are not checked: the rule that read them went with ComponentFacts.
                if (property.Name.LocalName == "PackageId" && directory.StartsWith(componentsRoot + "/", StringComparison.Ordinal))
                {
                    continue;
                }
                var expectedValue = property.Name.LocalName == "RootNamespace" ? RootNamespaces.GetValueOrDefault(name, name) : name;
                Assert.Equal(expectedValue, property.Value);
            }
        }
    }

    // framework/{src,tests,templates}/<Name>/<Name>.csproj sits in the solution folder named by its group
    // (/framework/src/ ...); template payloads under content/ are not solution projects.
    [Fact]
    public void EveryFrameworkProjectHasOneSolutionEntryInItsFrameworkGroup()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entries = Repository.Solution.Descendants("Project").Where(Repository.IsFrameworkEntry).ToArray();
        if (!Directory.Exists(Path.Combine(Repository.Root, Repository.FrameworkDirectory)))
        {
            Assert.Empty(entries);
            return;
        }
        var paths = entries.Select(entry => entry.Attribute("Path")!.Value.Replace('\\', '/')).Order().ToArray();
        var disk = Repository.SourceFiles(Repository.FrameworkRoot, "*.csproj", path => !path.Split(Path.DirectorySeparatorChar).Contains("content"))
            .Select(Repository.Relative).Order().ToArray();
        Assert.True(disk.SequenceEqual(paths, comparer), "Framework solution entries differ from framework/ on disk; fix with FIX_LAYOUT=1.");
        foreach (var entry in entries)
        {
            var path = entry.Attribute("Path")!.Value.Replace('\\', '/');
            var group = path[..path.LastIndexOf('/', path.LastIndexOf('/') - 1)];
            Assert.Equal("/" + group + "/", entry.Parent!.Attribute("Name")?.Value);
        }
    }

    [Fact]
    public void EveryCompiledFeatureProjectHasOneSolutionEntryInItsFeatureGroup()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entries = Repository.Solution.Descendants("Project").Where(Repository.IsFeatureEntry).ToArray();
        var paths = entries.Select(entry => entry.Attribute("Path")!.Value.Replace('\\', '/')).Order().ToArray();
        var disk = Repository.SourceFiles(Repository.FeatureRoot, "*.csproj").Select(Repository.Relative).Order().ToArray();
        Assert.True(disk.SequenceEqual(paths, comparer), "Compiled feature solution entries differ from features/ on disk.");
        foreach (var entry in entries)
        {
            var path = entry.Attribute("Path")!.Value.Replace('\\', '/');
            var group = path[..path.LastIndexOf('/', path.LastIndexOf('/') - 1)];
            Assert.Equal("/" + group + "/", entry.Parent!.Attribute("Name")?.Value);
        }
    }

    private static readonly HashSet<string> NonArchitectureSolutionProjects = new(StringComparer.Ordinal)
    {
        "IntoChat.DevBox.Agent",
        "IntoChat.OS.Desktop",
        "IntoChat.OS.Sandbox",
    };

    [Fact]
    public void EveryProductionSolutionProjectIsLoadedInProductionArchitecture()
    {
        var loaded = ProductionArchitecture.Assemblies
            .Select(static assembly => assembly.GetName().Name!)
            .ToHashSet(StringComparer.Ordinal);

        var expected = Repository.Projects.Values
            .Where(static project => !Repository.IsTestProject(project)
                && !project.Name.EndsWith(".Generators", StringComparison.Ordinal)
                && !NonArchitectureSolutionProjects.Contains(project.Name))
            .Select(static project => project.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var missing = expected.Where(name => !loaded.Contains(name)).ToArray();
        Assert.True(
            missing.Length == 0,
            "Production solution projects missing from ProductionArchitecture.Assemblies (check ArchitectureProject glob in IntoChat.OS.Architecture.Tests.Unit.csproj):\n"
            + string.Join('\n', missing));

        var leakedTests = loaded.Where(static name => name.EndsWith(".Tests", StringComparison.Ordinal) || name.Contains(".Tests.", StringComparison.Ordinal)).ToArray();
        Assert.True(leakedTests.Length == 0, "Test assemblies leaked into ProductionArchitecture.Assemblies:\n" + string.Join('\n', leakedTests));
    }

    [Fact]
    public void OnlyDesktopLauncherProjectReferencesVelopackAndSovereignKernelNeverReferencesDesktop()
    {
        Assert.DoesNotContain(
            Repository.Projects.Keys,
            static name => name.Contains("Appliance", StringComparison.OrdinalIgnoreCase));

        var velopackUsers = Repository.Projects.Values
            .Where(static project => Repository.PackageReferences(project.Path)
                .Any(static pkg => pkg.Equals("Velopack", StringComparison.OrdinalIgnoreCase)
                    || pkg.StartsWith("Velopack.", StringComparison.OrdinalIgnoreCase)))
            .Select(static project => project.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["IntoChat.OS.Desktop"], velopackUsers);

        var desktopConsumers = Repository.Projects.Values
            .Where(static project => !Repository.IsTestProject(project)
                && Repository.References(project.Path).Contains("IntoChat.OS.Desktop", StringComparer.OrdinalIgnoreCase))
            .Select(static project => project.Name)
            .ToArray();

        Assert.Empty(desktopConsumers);
    }

    // null stands for "no folder": the project is a direct child of the solution.
    private static string?[] ExpectedFolders(string group, string sourceRoot)
    {
        if (group == sourceRoot)
        {
            return [null];
        }
        var segments = (sourceRoot == "." ? group : group[(sourceRoot.Length + 1)..]).Split('/')
            .Select(segment => segment.StartsWith(Prefix, StringComparison.Ordinal) ? segment[Prefix.Length..] : segment)
            .ToArray();
        var folder = "/" + string.Join('/', segments) + "/";
        // A module's Contracts/, implementation and tests/ directories (by module, R4-03) are grouped either with the module or
        // as their own subfolder. Slnd/slnx may also flatten all entries to root.
        return segments[^1] is "tests" or "Contracts" or "Generators" or Repository.SourceFolder
            ? [null, folder, "/" + string.Join('/', segments[..^1]) + "/"]
            : [null, folder];
    }
}
