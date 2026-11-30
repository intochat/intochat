namespace IntoChat.OS.Architecture.Tests.Unit;

// Owner decision (a) for item 857: a flow that acts for the brain's owner is a declared [OwnerDelegate], never a bare person. Every
// EdgeAuthority.OnBehalfOf in product source names its delegate's type (AuthorityShadowFacts audits what each declares).
public sealed class OwnerDelegateFacts
{
    [Fact]
    public void EveryOnBehalfOfNamesADeclaredDelegate()
    {
        var bare = Repository.Projects.Values
            .Where(project => !Repository.IsTestProject(project))
            .SelectMany(project => Directory.EnumerateFiles(project.Directory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(path => File.ReadLines(path).Select((line, index) => (path, line, index)))
            .Where(hit => hit.line.Contains(".OnBehalfOf(", StringComparison.Ordinal) && !hit.line.Contains("typeof(", StringComparison.Ordinal))
            .Select(hit => $"{Path.GetRelativePath(Repository.Root, hit.path)}:{hit.index + 1}")
            .ToArray();

        Assert.True(bare.Length == 0, "OnBehalfOf without a declared delegate: " + string.Join(", ", bare));
    }
}
