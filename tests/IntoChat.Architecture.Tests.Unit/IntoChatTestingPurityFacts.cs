using System.Reflection;
using System.Xml.Linq;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class IntoChatTestingPurityFacts
{
    [Fact]
    public void IntoChatTestingAssemblyHasZeroReferencesToOsOrSoftware()
    {
        var assembly = Assembly.Load("IntoChat.Testing");
        var referenced = assembly.GetReferencedAssemblies()
            .Select(static a => a.Name)
            .OfType<string>()
            .ToArray();

        Assert.DoesNotContain(referenced, static name => name.Equals("IntoChat.OS", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, static name => name.Equals("IntoChat.Software", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IntoChatTestingProjectHasZeroProjectReferencesToOsOrSoftware()
    {
        var root = FindRepoRoot();
        var csproj = Path.Combine(root, "sdk", "IntoChat.Testing", "IntoChat.Testing.csproj");
        var projectRefs = XDocument.Load(csproj)
            .Descendants("ProjectReference")
            .Select(static r => r.Attribute("Include")?.Value)
            .OfType<string>()
            .Select(static i => Path.GetFileNameWithoutExtension(i.Replace('\\', '/')))
            .ToArray();

        Assert.DoesNotContain(projectRefs, static name => name.Equals("IntoChat.OS", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(projectRefs, static name => name.Equals("IntoChat.Software", StringComparison.OrdinalIgnoreCase));
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"IntoChat.slnx not found above {AppContext.BaseDirectory}.");
    }
}
