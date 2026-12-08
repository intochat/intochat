using System.Text.Json;
using System.Xml.Linq;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class KernelLayoutFacts
{
    private static readonly string SrcPrefix = "s" + "rc/";

    private static string SystemOneHostingStatePath()
        => Path.Combine(Repository.ProjectNamed("IntoChat.OS.AppHost").Directory, "Hosting", "Modules", "AI", "Configuration", "SystemOneHostingState.cs");

    private static string ClientOrleansCsprojPath()
        => Repository.ProjectNamed("IntoChat.OS.Host").Path;

    private static string ClientOrleansDirectory()
        => Path.Combine(Repository.ProjectNamed("IntoChat.OS.Host").Directory, "Client");

    private static string ContractManifestPath()
        => Path.Combine(Repository.ProjectNamed("IntoChat.OS.Architecture.Tests.Unit").Directory, "ContractManifest.json");

    [Fact]
    public void SystemOneHostingState_ConformsToModuleLayoutAndSeparation()
    {
        var path = SystemOneHostingStatePath();
        Assert.True(File.Exists(path), $"SystemOneHostingState.cs must exist at '{path}'");

        var content = File.ReadAllText(path);
        Assert.Contains("\"" + SrcPrefix + "Modules/AI/systemone-adapter\"", content, StringComparison.Ordinal);
        Assert.DoesNotContain("\"/" + SrcPrefix + "Modules/AI/", content, StringComparison.Ordinal);
        Assert.DoesNotContain("../", content, StringComparison.Ordinal);
        Assert.Contains("public const string SystemOneResourceName = \"systemone\";", content, StringComparison.Ordinal);
        Assert.Contains("public const string SystemOneApiKeyLocal = \"local\";", content, StringComparison.Ordinal);
        Assert.Contains("ModuleConfiguration.EnvironmentName", content, StringComparison.Ordinal);

        var kernelTypes = typeof(IntoChat.OS.Kernel.OperatingSystemModules).Assembly.GetTypes().Select(t => t.Name).ToList();
        Assert.DoesNotContain("IntoChatOSNamesForward", kernelTypes);
        Assert.DoesNotContain("LegacyTypeNames", kernelTypes);
    }

    [Fact]
    public void HostClientOrleans_FollowsInternalsVisibleToAndSourceLayout()
    {
        var csprojPath = ClientOrleansCsprojPath();
        Assert.True(File.Exists(csprojPath), $"Csproj must exist at {csprojPath}");

        var xml = XDocument.Load(csprojPath);
        Assert.NotNull(xml.Root);
        Assert.Equal("Project", xml.Root.Name.LocalName);

        var hostIvts = xml.Descendants("InternalsVisibleTo").Select(x => x.Attribute("Include")?.Value).ToList();
        Assert.DoesNotContain("", hostIvts);
        Assert.Equal(hostIvts.Count, hostIvts.Distinct().Count());

        var propsXml = Repository.ModuleRoots.Select(root => XDocument.Load(Path.Combine(root, "Directory.Build.props"))).ToList();
        var ivtElements = hostIvts
            .Concat(propsXml.SelectMany(props => props.Descendants("InternalsVisibleTo")).Select(x => x.Attribute("Include")?.Value))
            .Where(x => x != null)
            .ToList();

        Assert.NotEmpty(ivtElements);
        Assert.All(ivtElements, elem => Assert.StartsWith("IntoChat.OS.", elem, StringComparison.Ordinal));

        var dir = ClientOrleansDirectory();
        Assert.True(File.Exists(Path.Combine(dir, "BrainClient.cs")));
        Assert.True(File.Exists(Path.Combine(dir, "OrleansBrain.cs")));
    }

    [Fact]
    public void ContractManifest_IsPresentValidAndTracksCoreContracts()
    {
        var manifestPath = ContractManifestPath();
        Assert.True(File.Exists(manifestPath), $"ContractManifest.json must exist at '{manifestPath}'");
        Assert.True(new FileInfo(manifestPath).Length > 10_000);

        var factsPath = Path.Combine(Repository.ProjectNamed("IntoChat.OS.Architecture.Tests.Unit").Directory, "ContractManifestFacts.cs");
        Assert.True(File.Exists(factsPath));

        var content = File.ReadAllText(manifestPath);
        using var doc = JsonDocument.Parse(content);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        Assert.True(doc.RootElement.TryGetProperty("GrainInterfaces", out var grains));
        Assert.Equal(JsonValueKind.Object, grains.ValueKind);
        Assert.Contains("IntoChat.OS.Framework", content, StringComparison.Ordinal);
        Assert.Contains("IdentityDirectoryChanged", content, StringComparison.Ordinal);
        Assert.Contains("DirectoryChanged", content, StringComparison.Ordinal);
    }

    [Fact]
    public void DirectoryBuildAndPackagesProps_EnforceZeroWarningsNet11AndCpm()
    {
        var propsPath = Path.Combine(Repository.Root, "Directory.Build.props");
        Assert.True(File.Exists(propsPath));
        Assert.True(File.Exists(Path.Combine(Repository.Root, Repository.SolutionFile)));

        var content = File.ReadAllText(propsPath);
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<TreatWarningsAsErrors>false</TreatWarningsAsErrors>", content, StringComparison.Ordinal);
        Assert.Contains("<TargetFramework>net11.0</TargetFramework>", content, StringComparison.Ordinal);
        Assert.Contains("<Nullable>enable</Nullable>", content, StringComparison.Ordinal);
        Assert.Contains("<ImplicitUsings>enable</ImplicitUsings>", content, StringComparison.Ordinal);

        var packagesPath = Path.Combine(Repository.Root, "Directory.Packages.props");
        Assert.True(File.Exists(packagesPath));
        Assert.Contains("<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>", File.ReadAllText(packagesPath), StringComparison.Ordinal);
    }
}
