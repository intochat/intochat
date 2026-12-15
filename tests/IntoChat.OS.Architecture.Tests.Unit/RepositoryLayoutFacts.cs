namespace IntoChat.OS.Architecture.Tests.Unit;

// The architecture evidence project loads every production solution project. The solution layout and project
// naming rules belong to the build (the solution file and the project references); this fact keeps the one
// link the build cannot check: that a new production project is actually in ProductionArchitecture.Assemblies,
// so every reflection fact in this project sees it.
public sealed class RepositoryLayoutFacts
{
    private static readonly HashSet<string> NonArchitectureSolutionProjects = new(StringComparer.Ordinal)
    {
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
}
