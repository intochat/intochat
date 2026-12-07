using System.Text.Json;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class ToolRouterFacts
{
    private static IReadOnlyList<AIFunction> Fake(int count, string descriptionPrefix = "Fake tool number") =>
        [.. Enumerable.Range(1, count).Select(i =>
            (AIFunction)new ContractTool(
                new ToolSchema("Sample.IFake", $"fake_tool_{i}", $"Method{i}", $"{descriptionPrefix} {i}.", """{"type":"object","properties":{}}""", "fake/key", null, true),
                static (_, _, _, _, _) => Task.FromResult<JsonElement?>(null)))];

    private static IReadOnlyList<AIFunction> InoLikeTools()
    {
        Type[] contracts = [typeof(IFiles), typeof(IFocus), typeof(IData), typeof(IBehaviorHost), typeof(IUserSettings)];
        return
        [
            .. contracts.SelectMany(ToolSchemas.Of).Select(schema =>
                (AIFunction)new ContractTool(schema, static (_, _, _, _, _) => Task.FromResult<JsonElement?>(null))),
        ];
    }

    [Fact]
    public void RankLexicallyReturnsAllWhenFew() =>
        Assert.Equal(10, AgentToolSet.RankLexically(Fake(10), "anything", k: 8).Count);

    [Fact]
    public void RankLexicallyPicksTheFileToolForAFileRequest()
    {
        var routed = AgentToolSet.RankLexically(InoLikeTools(), "write a new text file called groceries.txt", k: 4);
        Assert.Contains(routed, static t => t.Name == "files_write");
    }

    [Fact]
    public async Task ToolsSearchEnablesMatchingToolsMidTurnForMultilingualQueries()
    {
        var pool = InoLikeTools().ToList();
        var active = new List<AITool>();
        var options = new ChatOptions { Tools = active };
        var searchFn = AgentToolSet.CreateToolsSearchFunction(pool, active, options);

        // Even if the user spoke Russian ("сколько контактов / запиши файл"), the model queries tools_search in English:
        _ = await searchFn.InvokeAsync(new AIFunctionArguments { ["query"] = "files write text" }, TestContext.Current.CancellationToken);

        Assert.Contains(active.OfType<AIFunction>(), static t => t.Name == "files_write");
        Assert.Contains(options.Tools!.OfType<AIFunction>(), static t => t.Name == "files_write");
    }
}
