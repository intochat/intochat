using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Workspace flows ask the model only through the shared agent engine: a flow seats an agent on a conversation (AgentFlow, the
// @engineer seats of EngineerFlow) and the conversation runs AgentTurnLoop. No flow builds a chat client or its own tool loop.
public sealed partial class WorkspaceFlowsHasNoModelLoopFacts
{
    private static readonly string FlowsRoot = Path.Combine(Repository.ModulesRoot, "Workspace", "Flows");

    [Fact]
    public void NoWorkspaceFlowBuildsAChatClientOrAToolLoop()
    {
        Assert.True(Directory.Exists(FlowsRoot), $"Expected {FlowsRoot} to exist.");
        var offenders = Directory.EnumerateFiles(FlowsRoot, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => Offences(File.ReadAllText(file)).Select(offence => $"{Repository.Relative(file)}: {offence}"))
            .ToArray();
        Assert.True(offenders.Length == 0, "A workspace flow runs its own model loop; seat an agent on a conversation instead:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void TheScanFindsAChatClientAndAToolLoop()
    {
        Assert.Equal(
            ["ChatClientBuilder", "IChatClient", "UseFunctionInvocation"],
            Offences("var client = new ChatClientBuilder(inner).UseFunctionInvocation().Build(); IChatClient c = client;").Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(Offences("// IChatClient in a comment is not code\nvar ok = 1;"));
    }

    internal static string[] Offences(string source)
    {
        var code = LineComment().Replace(source, string.Empty);
        return [.. Forbidden().Matches(code).Select(static m => m.Value).Distinct(StringComparer.Ordinal)];
    }

    [GeneratedRegex(@"\b(IChatClient|UseFunctionInvocation|ChatClientBuilder)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();

    [GeneratedRegex(@"//[^\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineComment();
}
