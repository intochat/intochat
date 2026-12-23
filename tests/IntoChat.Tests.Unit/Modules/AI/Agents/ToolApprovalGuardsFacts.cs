using IntoChat.Modules.AI.Agents.Tools;

namespace IntoChat.Tests.Unit.Modules.AI.Agents;

public sealed class ToolApprovalGuardsFacts
{
    [Theory]
    [InlineData(".env")]
    [InlineData("~/.ssh/id_ed25519")]
    [InlineData("../../outside/secrets.txt")]
    public void EvaluatePathHardGuard_BlocksProtectedPaths(string path)
        => Assert.NotNull(ToolApprovalGuards.EvaluatePathHardGuard(path));

    [Fact]
    public void EvaluatePathHardGuard_AllowsWorkspaceRelativePath()
        => Assert.Null(ToolApprovalGuards.EvaluatePathHardGuard("src/Feature/Widget.cs"));

    [Fact]
    public void EvaluateHardGuard_BlocksDestructiveShellCommand()
        => Assert.NotNull(ToolApprovalGuards.EvaluateHardGuard("os_shell_run", "git reset --hard HEAD~1", null));

    [Theory]
    [InlineData("ilspycmd Foo.dll | Select-String Bar", true)]
    [InlineData("git status | Select-Object -First 5", true)]
    [InlineData("git log -n 5 | grep fix", true)]
    [InlineData("git status > out.txt", false)]
    [InlineData("Get-ChildItem | Out-File list.txt", false)]
    [InlineData("git reset --hard", false)]
    public void IsReadOnlyShellCommand_ClassifiesPipesAndRedirects(string command, bool expected)
        => Assert.Equal(expected, ToolApprovalGuards.IsReadOnlyShellCommand(command));
}
