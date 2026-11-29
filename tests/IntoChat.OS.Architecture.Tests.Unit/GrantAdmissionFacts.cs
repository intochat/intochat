using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// OS-38: grants have one admission path, GrantAccessAdmissionStage, which the identity module registers through
// GrantAdmissionHosting.AddGrantAdmission and the framework AccessGate runs on both runtimes. No other product project
// registers a grant stage or an admission stage, so no second path can decide grants beside it.
public sealed partial class GrantAdmissionFacts
{
    [Fact]
    public void OnlyTheIdentityModuleRegistersAGrantOrAdmissionStage()
    {
        var identity = Repository.ProjectNamed("IntoChat.OS.Modules.Identity");
        var offenders = Repository.ProjectFiles("*.cs", projects: project => !Repository.IsTestProject(project) && project.Name != identity.Name)
            .Where(path => Registration().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(Repository.Root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(offenders.Length == 0, "Only the identity module registers ICallFilterStage or IAccessAdmissionStage:\n" + string.Join('\n', offenders));
    }

    [GeneratedRegex(@"(Singleton|Scoped|Transient)\s*<\s*(\w+\.)*(ICallFilterStage|IAccessAdmissionStage)\b")]
    private static partial Regex Registration();
}
