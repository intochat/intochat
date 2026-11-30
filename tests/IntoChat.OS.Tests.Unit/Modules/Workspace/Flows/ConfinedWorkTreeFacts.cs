using System.Security;
using System.Text.Json;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// One candidate worktree as the Engineer specialist's file and Roslyn tools see it (ConfinedWorkTreeSandbox): no path leaves the
// worktree, nothing touches .git or an instruction file, writes obey the change policy and its changed-file budget, and with a
// ratified slice every write stays inside the slice's owned paths.
public sealed class ConfinedWorkTreeFacts : IDisposable
{
    private readonly string _tree = Path.Combine(Path.GetTempPath(), "intochat-confined-" + Guid.NewGuid().ToString("N")[..8]);

    public ConfinedWorkTreeFacts()
    {
        Directory.CreateDirectory(Path.Combine(_tree, "code"));
        File.WriteAllText(Path.Combine(_tree, ".git"), "gitdir: C:/fake/gitdir/worktrees/wt1\n");
        File.WriteAllText(Path.Combine(_tree, "code", "App.cs"), "namespace Demo;\npublic static class App { public static int V => 1; }\n");
        File.WriteAllText(Path.Combine(_tree, "code", "Other.cs"), "namespace Demo;\npublic static class Other { }\n");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try { Directory.Delete(_tree, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string OnDisk(string path) => File.ReadAllText(Path.Combine(_tree, path));

    [Theory]
    [InlineData("../outside.cs", false)]
    [InlineData("code/../../outside.cs", false)]
    [InlineData(".git", false)]
    [InlineData(".git/config", false)]
    [InlineData(".github/workflows/ci.yml", true)]
    [InlineData("CLAUDE.md", true)]
    [InlineData("code/AGENTS.md", true)]
    [InlineData("code/payload.exe", true)]
    public void NoPathLeavesTheWorktreeOrTouchesGitOrAnInstructionFile(string path, bool write)
    {
        var sandbox = new ConfinedWorkTreeSandbox(_tree);

        Assert.Throws<SecurityException>(() => sandbox.ResolveConfinedPath(path, requireWriteAllowed: write, allowDirectory: false));
    }

    [Fact]
    public async Task ReadsAndListsStayInsideTheWorktreeAndHideGit()
    {
        var sandbox = new ConfinedWorkTreeSandbox(_tree);

        var listed = sandbox.ListFiles(null, null);
        Assert.Contains("code/App.cs", listed, StringComparison.Ordinal);
        Assert.DoesNotContain(".git", listed, StringComparison.Ordinal);
        Assert.Contains("public static int V => 1;", await sandbox.ReadFileAsync("code/App.cs", Ct), StringComparison.Ordinal);
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.ReadFileAsync("../outside.cs", Ct));
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("../outside.cs", "x", Ct));
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("CLAUDE.md", "x", Ct));
        Assert.Empty(sandbox.TouchedFiles);
    }

    [Fact]
    public async Task WritesObeyTheChangePolicyAndItsChangedFileBudget()
    {
        var policy = new ChangePolicy(maxChangedFiles: 1, allowedExtensions: [".cs"], blockedFileNames: ["SECRET_NOTES.cs"]);
        var sandbox = new ConfinedWorkTreeSandbox(_tree, policy);

        await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("README.md", "disallowed", Ct));
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("code/SECRET_NOTES.cs", "namespace Demo;", Ct));
        await sandbox.WriteFileAsync("code/First.cs", "namespace Demo;", Ct);
        // The budget counts distinct files: the same file again is allowed, a second one is not.
        await sandbox.ReplaceInFileAsync("code/First.cs", "namespace Demo;", "namespace Demo.First;", Ct);
        var overBudget = await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("code/Second.cs", "namespace Demo;", Ct));
        Assert.Contains("Maximum of 1 modified files reached", overBudget.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.ReplaceInFileAsync("code/App.cs", "V => 1", "V => 2", Ct));

        Assert.Equal(["code/First.cs"], sandbox.TouchedFiles);
        Assert.False(File.Exists(Path.Combine(_tree, "README.md")));
        Assert.False(File.Exists(Path.Combine(_tree, "code", "Second.cs")));
        Assert.Contains("V => 1", OnDisk("code/App.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBudgetCountsFilesTouchedOnEarlierCalls()
    {
        var policy = new ChangePolicy(maxChangedFiles: 1, allowedExtensions: [".cs"], blockedFileNames: []);
        var sandbox = new ConfinedWorkTreeSandbox(_tree, policy, alreadyTouched: ["code/App.cs"]);

        await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("code/Second.cs", "namespace Demo;", Ct));
        await sandbox.ReplaceInFileAsync("code/App.cs", "V => 1", "V => 2", Ct);

        Assert.Equal(["code/App.cs"], sandbox.TouchedFiles);
    }

    [Fact]
    public async Task WithARatifiedSliceEveryWriteStaysInsideItsOwnedPaths()
    {
        var roslyn = new WorktreeRoslynAnalyzer();
        var sandbox = new ConfinedWorkTreeSandbox(_tree, ChangePolicy.Default, roslyn, sliceOwnedPaths: ["code/App.cs"], new InoCodeOrchestrator(roslyn, ChangePolicy.Default));

        var write = await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("code/Other.cs", "namespace Demo;\npublic static class Other { public static int X => 9; }\n", Ct));
        Assert.Contains("Slice file-ownership violation", write.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.WriteFileAsync("code/New.cs", "namespace Demo;", Ct));
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.ReplaceInFileAsync("code/Other.cs", "class Other { }", "class Other { int X; }", Ct));
        await Assert.ThrowsAsync<SecurityException>(() => sandbox.ApplyRoslynBatchEditAsync(
            [new RoslynBatchEditArg("add_or_replace_member", "code/Other.cs", "Other", "X", null, "public static int X => 9;", null, null)], Ct));
        Assert.Empty(sandbox.TouchedFiles);
        Assert.Equal("namespace Demo;\npublic static class Other { }\n", OnDisk("code/Other.cs"));
        Assert.False(File.Exists(Path.Combine(_tree, "code", "New.cs")));

        // Inside the slice the same edits go through.
        await sandbox.ReplaceInFileAsync("code/App.cs", "V => 1", "V => 42", Ct);
        var batch = await sandbox.ApplyRoslynBatchEditAsync(
            [new RoslynBatchEditArg("add_or_replace_member", "code/App.cs", "App", "Triple", null, "public static int Triple(int x) => x * 3;", null, null)], Ct);
        using (var result = JsonDocument.Parse(batch))
        {
            Assert.True(result.RootElement.GetProperty("ok").GetBoolean(), batch);
        }

        Assert.Equal(["code/App.cs"], sandbox.TouchedFiles);
        Assert.Contains("V => 42", OnDisk("code/App.cs"), StringComparison.Ordinal);
        Assert.Contains("public static int Triple(int x) => x * 3;", OnDisk("code/App.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RoslynToolsReadSymbolsAndDiagnosticsInsideTheWorktreeOnly()
    {
        var roslyn = new WorktreeRoslynAnalyzer();
        var sandbox = new ConfinedWorkTreeSandbox(_tree, ChangePolicy.Default, roslyn);

        Assert.Contains("App", await sandbox.InspectRoslynSymbolsAsync("App", Ct), StringComparison.Ordinal);
        using (var diagnostics = JsonDocument.Parse(await sandbox.InspectRoslynDiagnosticsAsync("code/App.cs", Ct)))
        {
            Assert.True(diagnostics.RootElement.GetProperty("ok").GetBoolean());
        }

        await Assert.ThrowsAsync<SecurityException>(() => sandbox.InspectRoslynDiagnosticsAsync("../outside.cs", Ct));
    }

    // The specialist's AST edit tool declares a typed array of edits whose kind and path are required, so a model cannot send a
    // bare string or an edit without a target file.
    [Fact]
    public void TheRoslynBatchEditToolDeclaresATypedArrayOfEditsWithKindAndPathRequired()
    {
        var tool = Assert.Single(ToolSchemas.Of(typeof(IWorktreeEdits)), static s => s.Method == nameof(IWorktreeEdits.RoslynBatchEdit));
        Assert.Equal("engineer_worktree_roslyn_batch_edit", tool.Name);
        Assert.False(tool.ReadOnly);

        using var schema = JsonDocument.Parse(tool.ParametersJson);
        var properties = schema.RootElement.GetProperty("properties");
        Assert.Equal("integer", properties.GetProperty("candidate").GetProperty("type").GetString());
        var edits = properties.GetProperty("edits");
        Assert.Equal("array", edits.GetProperty("type").GetString());
        var items = edits.GetProperty("items");
        Assert.Equal("object", items.GetProperty("type").GetString());
        var itemProperties = items.GetProperty("properties");
        foreach (var field in new[] { "kind", "path", "typeName", "memberName", "namespaceName", "source", "typeKind", "baseTypes" })
        {
            Assert.True(itemProperties.TryGetProperty(field, out _), $"roslyn_batch_edit items should declare '{field}': {tool.ParametersJson}");
        }

        var required = items.GetProperty("required").EnumerateArray().Select(static e => e.GetString()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("kind", required);
        Assert.Contains("path", required);
        var top = schema.RootElement.GetProperty("required").EnumerateArray().Select(static e => e.GetString()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("candidate", top);
        Assert.Contains("edits", top);
    }
}
