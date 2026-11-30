using System.Xml.Linq;

namespace IntoChat.OS.Architecture.Tests.Unit;

// DigitalBrain.Testing carries TestCallers, which sets a caller's standing and agency directly (item 857, step 1a). It is a test
// package: no product project may reference it, or the forge would ship.
public sealed class AuthorityTestingBoundaryFacts
{
    [Fact]
    public void NoProductProjectReferencesTheTestingPackage()
    {
        var offenders = Repository.Projects.Values
            .Where(project => !Repository.IsTestProject(project))
            .Where(project => XDocument.Load(project.Path).Descendants("ProjectReference")
                .Select(reference => reference.Attribute("Include")?.Value.Replace('\\', '/') ?? string.Empty)
                .Any(include => include.EndsWith("/DigitalBrain.Testing.csproj", StringComparison.Ordinal)))
            .Select(project => project.Name)
            .ToArray();

        Assert.True(offenders.Length == 0, "Product projects referencing DigitalBrain.Testing: " + string.Join(", ", offenders));
    }
}
