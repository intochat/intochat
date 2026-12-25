using System.Runtime.CompilerServices;
using IntoChat.Contracts;
using IntoChat.Software;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Assistant.Tests.Unit;

public sealed class Wave2CapabilityBeltFacts
{
    [Fact]
    public async Task BuildBeltAsync_CapsActiveToolsAtTwelveSlots_AndPinsToolsSearch()
    {
        var dispatcher = new FakeContractDispatcher(CreateManyContracts(20));
        var toolset = new SoftwareContractToolset(dispatcher, mcpTools: null, brainId: "owner");

        var belt = await toolset.BuildBeltAsync([], null, "list everything", TestContext.Current.CancellationToken);

        Assert.Equal(CapabilityBelt.MaxBeltSlots, belt.ActiveTools.Count);
        Assert.Contains(belt.ActiveTools, static t => t.Name == "tools_search");
        Assert.Contains(belt.ActiveTools, static t => t.Name == "software_list_contracts");
        Assert.Contains(belt.ActiveTools, static t => t.Name == "software_call");
    }

    [Fact]
    public async Task SearchTools_PromotesMatchesOntoBelt_AndEvictsOldestDynamicSlot()
    {
        var dispatcher = new FakeContractDispatcher(CreateManyContracts(18));
        var toolset = new SoftwareContractToolset(dispatcher, mcpTools: null, brainId: "owner");
        var belt = await toolset.BuildBeltAsync([], null, "alpha", TestContext.Current.CancellationToken);

        var initialFirstDynamic = belt.ActiveTools[3].Name;
        var searchResult = belt.SearchTools("tool17");

        Assert.Contains("svc_tool17", searchResult);
        Assert.Equal(CapabilityBelt.MaxBeltSlots, belt.ActiveTools.Count);
        Assert.Contains(belt.ActiveTools, static t => t.Name == "svc_tool17");
        Assert.DoesNotContain(belt.ActiveTools, t => t.Name == initialFirstDynamic);
        Assert.Contains("tools_search", belt.ToolsCalled);
        Assert.Contains(belt.ActiveTools, static t => t.Name == "tools_search");
    }

    [Fact]
    public async Task BuildBeltAsync_ScoresActiveSkillsAndPromptKeywords_IntoInitialDynamicSlots()
    {
        var dispatcher = new FakeContractDispatcher(CreateManyContracts(20));
        var toolset = new SoftwareContractToolset(dispatcher, mcpTools: null, brainId: "owner");

        var belt = await toolset.BuildBeltAsync(
            activeSkillIds: ["tool15"],
            requiredCapabilities: ["tool19"],
            prompt: "please run tool18 now",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(belt.ActiveTools, static t => t.Name == "svc_tool15");
        Assert.Contains(belt.ActiveTools, static t => t.Name == "svc_tool18");
        Assert.Contains(belt.ActiveTools, static t => t.Name == "svc_tool19");
    }

    [Fact]
    public async Task AssistantTurnPipeline_ExecutesToolCallRecovery_ThroughFunctionInvokingChatClient()
    {
        var dispatcher = new FakeContractDispatcher(CreateManyContracts(2));
        var chatClient = new PseudoToolCallChatClient();
        var pipeline = new AssistantTurnPipeline(
            new CognitiveTurnPreflight(),
            new CapabilityGapAdvisor(),
            Options.Create(new AssistantOptions { EnableSystemOneFastPath = false }),
            contractDispatcher: dispatcher);

        var result = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest("owner", "run tool0", ChatClient: chatClient),
            TestContext.Current.CancellationToken);

        Assert.Equal("Recovered reply: ok-tool0", result.ReplyText);
        Assert.Contains("svc.tool0", result.Receipt.ActiveSkillIds);
    }

    private static IReadOnlyList<ContractDescriptor> CreateManyContracts(int count)
    {
        var methods = new List<ContractMethod>(count);
        for (var i = 0; i < count; i++)
        {
            methods.Add(new ContractMethod($"tool{i}", $"tool{i}()", RequiresPersonApproval: false));
        }

        return
        [
            new ContractDescriptor(
                Alias: "svc",
                FullName: "IntoChat.Tests.ISvc",
                ShortName: "ISvc",
                Namespace: "IntoChat.Tests",
                DefaultNeuronType: null,
                IsAuthority: false,
                AllAliases: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "svc" },
                Methods: methods)
        ];
    }

    private sealed class FakeContractDispatcher(IReadOnlyList<ContractDescriptor> contracts) : ISoftwareContractDispatcher
    {
        public IReadOnlyList<ContractDescriptor> ListContracts() => contracts;

        public Task<ContractInvocationResult> InvokeAsync(
            ContractInvocationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ContractInvocationResult(true, $"\"ok-{request.Method}\""));
    }

    private sealed class PseudoToolCallChatClient : IChatClient
    {
        private int _calls;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            _calls++;
            if (_calls == 1)
            {
                const string pseudo = "<tool_call>{\"name\":\"svc_tool0\",\"arguments\":{\"key\":\"default\",\"argumentsJson\":\"{}\"}}</tool_call>";
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, pseudo)));
            }

            var toolResult = messages
                .Where(static m => m.Role == ChatRole.Tool)
                .SelectMany(static m => m.Contents.OfType<FunctionResultContent>())
                .LastOrDefault()?.Result?.ToString() ?? "missing";
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, $"Recovered reply: {toolResult.Trim('\"')}")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            yield return new ChatResponseUpdate(ChatRole.Assistant, resp.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
