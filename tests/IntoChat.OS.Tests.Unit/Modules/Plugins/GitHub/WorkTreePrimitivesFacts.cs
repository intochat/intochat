using System.Reflection;
using System.Text.Json;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Tests.Unit;

public sealed class WorkTreePrimitivesFacts
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ValueObjectsEnforcePrivateCtorNoImplicitStringAndStrictValidation()
    {
        foreach (var type in new[] { typeof(RepositoryId), typeof(BranchName), typeof(CommitSha), typeof(RepoPath), typeof(ChangeSet) })
        {
            Assert.False(type.IsValueType, $"{type.Name} must be a non-defaultable reference type.");
            Assert.Empty(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            Assert.DoesNotContain(type.GetMethods(BindingFlags.Public | BindingFlags.Static), m => m.Name == "op_Implicit" && m.ReturnType == typeof(string));
        }

        foreach (var raw in new[] { "os", "intochat/os", "my-org/repo_1.git" })
        {
            var id = RepositoryId.Parse(raw);
            Assert.Equal(raw, id.Value);
            Assert.Equal(id, JsonSerializer.Deserialize<RepositoryId>(JsonSerializer.Serialize(id, Json), Json));
        }

        foreach (var bad in new[] { "", "   ", "intochat/os\nRemote: https://evil.example/x.git", "../escape", "foo\\bar", "/leading", "trailing/", "a//b" })
        {
            Assert.False(RepositoryId.TryParse(bad, out _));
            Assert.Throws<ArgumentException>(() => RepositoryId.Parse(bad));
        }

        foreach (var raw in new[] { "main", "ino/fix-typo-1234", "refactor/ddd-clean-os" })
        {
            var branch = BranchName.Parse(raw);
            Assert.Equal(raw, branch.Value);
            Assert.Equal($"refs/heads/{raw}", branch.RemoteRef);
            Assert.Equal(branch, JsonSerializer.Deserialize<BranchName>(JsonSerializer.Serialize(branch, Json), Json));
        }

        foreach (var bad in new[] { "", "-bad", "a..b", "a@{b}", "bad branch", "bad\nbranch", "branch.lock", "a//b" })
        {
            Assert.False(BranchName.TryParse(bad, out _));
            Assert.Throws<ArgumentException>(() => BranchName.Parse(bad));
        }

        foreach (var bad in new[] { "../outside.cs", "/etc/passwd", "C:\\temp\\a.cs", "./a.cs", "a//b.cs", "a/./b.cs", "a\0b.cs", "" })
        {
            Assert.False(RepoPath.TryParse(bad, out _));
            Assert.Throws<ArgumentException>(() => RepoPath.Parse(bad));
        }
    }

    [Fact]
    public void ChangeSetDeduplicatesSortsAndCountsDiffLines()
    {
        var sha = CommitSha.Parse(new string('1', 40));
        var diff = "--- a/code/B.cs\n+++ b/code/B.cs\n@@ -1,2 +1,2 @@\n-old\n+new1\n+new2\n";
        var set = ChangeSet.FromDiff(
            sha,
            [RepoPath.Parse("code\\B.cs"), RepoPath.Parse("code/A.cs"), RepoPath.Parse("code/B.cs")],
            diff);

        Assert.Equal([RepoPath.Parse("code/A.cs"), RepoPath.Parse("code/B.cs")], set.ChangedFiles);
        Assert.Equal(2, set.Additions);
        Assert.Equal(1, set.Deletions);

        var roundTripped = JsonSerializer.Deserialize<ChangeSet>(JsonSerializer.Serialize(set, Json), Json);
        Assert.NotNull(roundTripped);
        Assert.Equal(set.Commit, roundTripped.Commit);
        Assert.Equal(set.ChangedFiles, roundTripped.ChangedFiles);
    }
}
