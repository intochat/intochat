using System.Text.RegularExpressions;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Builds are version-independent by default (0.0.0 in Directory.Build.props) and release tags stamp
// IntoChatOSVersion only at pack/release time; no committed VERSION file or VersionSuffix may remain.
public sealed partial class PackagingFacts
{
    // MIT is stamped from Directory.Build.props only and covers every package (D-09, P2-D-27); no project
    // overrides or adds a licence of its own.
    [Fact]
    public void EveryPackableProjectIsMit()
    {
        var props = File.ReadAllText(Path.Combine(Repository.Root, "Directory.Build.props"));
        Assert.Contains("<PackageLicenseExpression>MIT</PackageLicenseExpression>", props, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(props, "<PackageLicenseExpression", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("IntoChatOSSdkPackage", props, StringComparison.Ordinal);
        var packable = Repository.Projects.Values.Where(project => File.ReadAllText(project.Path).Contains("<IsPackable>true</IsPackable>", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(packable);
        Assert.All(packable, project =>
        {
            var csproj = File.ReadAllText(project.Path);
            Assert.DoesNotContain("PackageLicenseExpression", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("PackageLicenseFile", csproj, StringComparison.Ordinal);
        });
    }

    // A module that hosts its own contracts (IntoChatOSContractsHost) ships them inside its runtime package, so
    // that package is a runtime package; the declaration is the only thing that marks it.
    [Fact]
    public void AModuleThatHostsItsContractsIsARuntimePackage()
    {
        static bool DeclaresContractsHost(Repository.Project project)
        {
            var xml = File.ReadAllText(project.Path);
            if (xml.Contains("<IntoChatOSContractsHost>false</IntoChatOSContractsHost>", StringComparison.Ordinal))
            {
                return false;
            }
            if (xml.Contains("<IntoChatOSContractsHost>true</IntoChatOSContractsHost>", StringComparison.Ordinal))
            {
                return true;
            }
            for (var dir = Path.GetDirectoryName(project.Path); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                var props = Path.Combine(dir, "Directory.Build.props");
                if (File.Exists(props) && File.ReadAllText(props).Contains("<IntoChatOSContractsHost>true</IntoChatOSContractsHost>", StringComparison.Ordinal))
                {
                    return true;
                }
                if (string.Equals(Path.GetFullPath(dir), Path.GetFullPath(Repository.Root), StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }
            return false;
        }

        var hosts = Repository.Projects.Values.Where(DeclaresContractsHost).ToArray();
        Assert.All(hosts, project =>
        {
            Assert.False(project.Name.EndsWith(".Contracts", StringComparison.Ordinal), project.Name);
            Assert.Contains(ProductionArchitecture.Assemblies, assembly => assembly.GetName().Name == project.Name && ContractRing.IsHost(assembly));
        });
        Assert.Equal(hosts.Select(project => project.Name).Order(StringComparer.Ordinal),
            ProductionArchitecture.Assemblies.Where(assembly => Repository.Projects.ContainsKey(assembly.GetName().Name!) && ContractRing.IsHost(assembly)).Select(assembly => assembly.GetName().Name!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void BuildsAreVersionAgnosticWithNoCommittedVersionFile()
    {
        Assert.False(File.Exists(Path.Combine(Repository.Root, "VERSION")), "Committed VERSION file must remain removed; releases derive version from git tags.");
        var props = File.ReadAllText(Path.Combine(Repository.Root, "Directory.Build.props"));
        Assert.Contains("<IntoChatOSVersion Condition=\"'$(IntoChatOSVersion)' == ''\">0.0.0</IntoChatOSVersion>", props, StringComparison.Ordinal);
        Assert.Contains("<VersionPrefix>$(IntoChatOSVersion)</VersionPrefix>", props, StringComparison.Ordinal);
        Assert.DoesNotContain("<VersionSuffix>", props, StringComparison.Ordinal);
    }

    [Fact]
    public void OsHostIsPackableWithoutAFeaturesFolder()
    {
        var csproj = File.ReadAllText(Repository.ProjectNamed("IntoChat.OS.Kernel").Path);
        Assert.Contains("<IsPackable>true</IsPackable>", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("features", csproj, StringComparison.Ordinal);
    }

    // The image states its HTTP port twice (Dockerfile EXPOSE and ASPNETCORE_URLS) and the SDK publish profile states it
    // again (ContainerPort), while hosting and the Pulumi stack read IntoChatOSNames.ContainerHttpPort. A change on one
    // side fails here instead of publishing ingress to a port the image never binds.
    [Fact]
    public void TheContainerHttpPortMatchesTheImageAndPublishProfile()
    {
        var kernel = Repository.ProjectNamed("IntoChat.OS.Kernel").Directory;
        var lines = File.ReadAllLines(Path.Combine(kernel, "Dockerfile"));

        var exposed = lines.Where(line => line.StartsWith("EXPOSE ", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(exposed);
        Assert.All(exposed, line => Assert.Equal($"EXPOSE {IntoChatOSNames.ContainerHttpPort}", line.Trim()));

        var urls = lines
            .Where(line => line.Contains("ASPNETCORE_URLS=", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf("ASPNETCORE_URLS=", StringComparison.Ordinal) + "ASPNETCORE_URLS=".Length)..].Trim().TrimEnd('\\').Trim())
            .ToArray();
        Assert.NotEmpty(urls);
        Assert.All(urls, value => Assert.EndsWith($":{IntoChatOSNames.ContainerHttpPort}", value, StringComparison.Ordinal));

        var pubxml = File.ReadAllText(Path.Combine(kernel, "Properties", "PublishProfiles", "Container.pubxml"));
        Assert.Contains($"<ContainerPort Include=\"{IntoChatOSNames.ContainerHttpPort}\"", pubxml, StringComparison.Ordinal);
    }
}
