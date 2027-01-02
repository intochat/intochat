using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Software.Mesh.Contracts;
using Xunit;
using System.Reflection;
using System.Text.RegularExpressions;

namespace IntoChat.Software.Mesh.Specs;

public sealed partial class MeshPackageFacts
{
    private static readonly string[] RejectedTransportTerms = ["WireGuard", "BlindMeshRelay", "41973", "mesh__Options__"];

    [GeneratedRegex(@"^\| `(?<name>\w+)` \| `(?<type>\w+)` \| (?:`(?<value>[^`]+)`|unset) \|", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex OptionRow();

    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var asm = typeof(MeshSoftware).Assembly;
        var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
    }

    [Fact]
    public void ManifestIsWhatTheDescriptorProduces()
    {
        var manifest = ReadPackageFile("package.manifest.json");

        Assert.Equal(Normalize(SoftwareManifestCodec.SerializeDescriptor(MeshSoftware.Descriptor)), manifest);
    }

    [Theory]
    [InlineData("Runtime/Mesh/README.md")]
    [InlineData("MeshSoftware.cs")]
    [InlineData("package.manifest.json")]
    public void PackageTextNamesNoRejectedTransport(string relativePath)
    {
        var text = ReadPackageFile(relativePath);

        Assert.DoesNotContain(RejectedTransportTerms, term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReadmeListsExactlyTheOptionsThatExistWithTheirDefaults()
    {
        var readme = ReadPackageFile("Runtime/Mesh/README.md");
        var defaults = new MeshOptions();
        var expected = typeof(MeshOptions)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => $"{p.Name}:{p.PropertyType.Name}={Convert.ToString(p.GetValue(defaults), System.Globalization.CultureInfo.InvariantCulture)}")
            .Order(StringComparer.Ordinal);
        var documented = OptionRow().Matches(readme)
            .Select(static m => $"{m.Groups["name"].Value}:{m.Groups["type"].Value}={m.Groups["value"].Value}")
            .Order(StringComparer.Ordinal);

        Assert.Equal(expected, documented);
        Assert.Contains($"`{SoftwareConfiguration.Section(MeshSoftware.PackageId)}`", readme, StringComparison.Ordinal);
    }

    private static string ReadPackageFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Normalize(File.ReadAllText(Path.Combine(dir.FullName, "software", "intochat", "mesh", relativePath)));
    }

    private static string Normalize(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n');
}
