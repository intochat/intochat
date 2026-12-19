using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace DigitalBrain.Architecture.Tests.Unit;

public sealed class VocabularyRingFacts
{
    [Fact]
    public void TestingSiloReferencesNoAzure()
    {
        var project = Repository.ProjectNamed("DigitalBrain.Testing.Silo").Path;
        Assert.Equal(["DigitalBrain.Runtime.Orleans", "DigitalBrain.Testing"], Repository.ProjectReferences(project).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Repository.PackageReferences(project), package => package.Contains("Azure", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "Conformance", "Host", "HostConformanceFacts.cs")));
    }

    [Fact]
    public void Core_references_only_the_analyzer_as_analyzer()
    {
        Assert.Equal(["DigitalBrain.Analyzers"], Repository.ProjectReferences(Repository.ProjectNamed("DigitalBrain").Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Core_projects_reference_only_allowed_packages()
    {
        string[] expected = ["Microsoft.Extensions.Configuration.Binder", "Microsoft.Extensions.Http"];
        Assert.Equal(expected, Repository.PackageReferences(Repository.ProjectNamed("DigitalBrain").Path).Order(StringComparer.Ordinal));
    }
}

public sealed class CoreHasNoOrleansFacts
{
    public static readonly TheoryData<string> CoreProjects = new() { "DigitalBrain", "DigitalBrain.Identity.Local", "DigitalBrain.Runtime.Synapses", "DigitalBrain.Simulation", "DigitalBrain.Testing", "DigitalBrain.Testing.Bdd", "DigitalBrain.Analyzers", "DigitalBrain.Runtime.Http", "DigitalBrain.Deployment.Pulumi" };

    [Theory]
    [MemberData(nameof(CoreProjects))]
    public void Restore_graph_has_no_orleans(string name)
    {
        var project = Repository.ProjectNamed(name);
        Assert.True(File.Exists(project.Path), project.Path);
        var assets = Repository.AssetsFile(project);
        Assert.True(File.Exists(assets), $"{assets} is missing; restore {name} first.");

        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        var libraries = document.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name).ToList();

        Assert.DoesNotContain(libraries, library => library.StartsWith("Microsoft.Orleans", StringComparison.OrdinalIgnoreCase)
            || library.StartsWith("Orleans.", StringComparison.OrdinalIgnoreCase));
    }

    public static readonly TheoryData<string> CoreAssemblies = new() { "DigitalBrain", "DigitalBrain.Identity.Local", "DigitalBrain.Runtime.Synapses", "DigitalBrain.Simulation", "DigitalBrain.Testing", "DigitalBrain.Testing.Bdd", "DigitalBrain.Runtime.Http", "DigitalBrain.Deployment.Pulumi" };

    private static Assembly Anchor(string name) => name switch
    {
        "DigitalBrain" => typeof(Signal).Assembly,
        "DigitalBrain.Identity.Local" => typeof(DigitalBrain.Identity.Local.LocalIdentityHosting).Assembly,
        "DigitalBrain.Runtime.Synapses" => typeof(DigitalBrain.Runtime.Synapses.UnitLoader).Assembly,
        "DigitalBrain.Simulation" => typeof(DigitalBrain.Testing.TestOS).Assembly,
        "DigitalBrain.Testing" => typeof(DigitalBrain.Testing.SiloHost).Assembly,
        "DigitalBrain.Testing.Bdd" => typeof(DigitalBrain.Testing.Bdd.TestOsBddContext).Assembly,
        "DigitalBrain.Runtime.Http" => typeof(DigitalBrain.Runtime.Http.IModuleHttpSurface).Assembly,
        "DigitalBrain.Deployment.Pulumi" => typeof(DigitalBrain.Deployment.Pulumi.DeploymentNaming).Assembly,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void Assembly_references_no_orleans(string name)
    {
        var assembly = Anchor(name);
        Assert.Equal(name, assembly.GetName().Name);
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference =>
            reference.Name!.StartsWith("Orleans", StringComparison.Ordinal) || reference.Name.StartsWith("Microsoft.Orleans", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void Assembly_declares_no_orleans_namespace(string name)
    {
        var types = Anchor(name).GetTypes();
        Assert.NotEmpty(types);
        Assert.DoesNotContain(types, type => type.Namespace is { } ns
            && (ns == "Orleans" || ns.StartsWith("Orleans.", StringComparison.Ordinal) || ns.Split('.').Contains("Orleans")));
    }
}

public sealed class ReferenceClosureFacts
{
    [Fact]
    public void Core_closure_is_clean()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<Assembly>([typeof(Signal).Assembly]);
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                var name = reference.Name!;
                Assert.False(name.StartsWith("IntoChat.OS", StringComparison.Ordinal)
                    || name.StartsWith("Orleans", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.Orleans", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal), $"{assembly.GetName().Name} references {name}.");
                if (seen.Add(name) && name.StartsWith("DigitalBrain", StringComparison.Ordinal))
                {
                    pending.Push(Assembly.Load(reference));
                }
            }
        }
        Assert.Contains("System.Runtime", seen);
    }
}

public sealed class PackageIdAllowlistFacts
{
    private static readonly string[] Folders = [Repository.SourceRoot, Repository.TemplatesRoot];

    private const int Floor = 12;

    [Fact]
    public void Packable_ids_are_digitalbrain()
    {
        var packable = Folders
            .SelectMany(folder => Repository.SourceFiles(folder, "*.csproj"))
            .Select(path => (Path: path, Xml: XDocument.Load(path)))
            .Where(project => project.Xml.Descendants("IsPackable").Any(e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)))
            .Select(project => project.Xml.Descendants("PackageId").FirstOrDefault()?.Value.Trim() ?? Path.GetFileNameWithoutExtension(project.Path))
            .ToList();

        Assert.True(packable.Count >= Floor, $"Expected at least {Floor} packable projects, found {packable.Count}.");
        Assert.All(packable, id => Assert.Matches("^DigitalBrain(\\.|$)", id));
    }
}

public sealed class VersionFacts
{
    [Fact]
    public void Version_default_is_bare_semver_with_no_version_file()
    {
        var directory = new DirectoryInfo(Repository.Root);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Build.props"))) { directory = directory.Parent; }
        Assert.NotNull(directory);
        Assert.False(File.Exists(Path.Combine(directory.FullName, "VERSION")));
        var props = XDocument.Load(Path.Combine(directory.FullName, "Directory.Build.props"));
        var defaultVersion = props.Descendants("IntoChatOSVersion").FirstOrDefault()?.Value.Trim();
        Assert.NotNull(defaultVersion);
        Assert.Matches("^\\d+\\.\\d+\\.\\d+$", defaultVersion);
    }
}

public sealed class NuGetConfigFacts
{
    [Fact]
    public void Sources_are_remote_only()
    {
        var directory = new DirectoryInfo(Repository.Root);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "nuget.config"))) { directory = directory.Parent; }
        Assert.NotNull(directory);
        var config = XDocument.Load(Path.Combine(directory.FullName, "nuget.config"));
        var sources = config.Descendants("packageSources").Elements("add").Select(e => e.Attribute("value")!.Value).ToList();

        Assert.NotEmpty(sources);
        Assert.NotEmpty(config.Descendants("packageSources").Elements("clear"));
        Assert.All(sources, value =>
        {
            Assert.StartsWith("https://", value, StringComparison.Ordinal);
            Assert.DoesNotContain("local-feed", value, StringComparison.OrdinalIgnoreCase);
        });
        Assert.NotEmpty(config.Descendants("packageSourceMapping"));
    }
}
