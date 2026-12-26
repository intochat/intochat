using System.Text;
using IntoChat.AI.Agents.Tools;
using IntoChat.AI.Memory;
using IntoChat.Assistant.Internal.Providers;
using IntoChat.Assistant.Internal.Tools;
using IntoChat.Assistant.Work;
using IntoChat.Capabilities.Cas;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Memory;
using IntoChat.Testing;
using IntoChat.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;
using ModelRole = IntoChat.Sdk.AI.ModelRole;

namespace IntoChat.Assistant.Specs;

[Binding]
public sealed class AssistantSteps : IAsyncDisposable
{
    private SoftwareTestHarness<AssistantSoftware>? _harness;
    private InMemoryFastCdcInformationStore? _cas;
    private FakeProviderFactory? _providerFactory;
    private CapabilityBelt? _belt;
    private IList<AITool>? _selectedTools;
    private AiAskResult? _lastAsk;
    private ToolExecutionDecision? _lastToolDecision;
    private OrchestrationRunDto? _lastRun;
    private EgmReviewReportDto? _lastEgm;
    private string _brain = "alice";

    [Given(@"""(.*)"" boots AssistantSoftware with fake IDecisionGate, IMemory, and ICasStore")]
    public async Task GivenBoots(string user)
    {
        _brain = user;
        _cas = new InMemoryFastCdcInformationStore();
        _providerFactory = new FakeProviderFactory();
        _belt = new CapabilityBelt();

        _harness = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton<IFastCdcInformationStore>(_cas);
                services.AddSingleton<IProviderChatClientFactory>(_providerFactory);
                services.AddSingleton(_belt);
            });
    }

    [Given(@"IDecisionGate returns a System-1 fast-path reply ""(.*)""")]
    public void GivenDecisionGateReturnsFastPath(string reply)
    {
        FakeDecisionGateNeuron.NextFastPathReply = reply;
    }

    [When(@"""(.*)"" asks ""(.*)""")]
    public async Task WhenAsks(string _, string prompt)
    {
        var ask = _harness!.Get<IAiAsk>("default");
        _lastAsk = await ask.AskAsync("You are Ino.", prompt);
    }

    [Then(@"the reply text is ""(.*)"" with model ""(.*)"" and (\d+) LLM calls")]
    public void ThenReplyTextMatches(string expectedText, string expectedModel, int expectedCalls)
    {
        Assert.NotNull(_lastAsk);
        Assert.Equal(expectedText, _lastAsk!.Text);
        Assert.Equal(expectedModel, _lastAsk.ModelId);
        Assert.Equal(expectedCalls, _providerFactory!.CallCount);
    }

    [Given(@"(\d+) tools are registered in CapabilityBelt")]
    public void GivenToolsRegistered(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var idx = i;
            _belt!.Register(AIFunctionFactory.Create(() => $"ok-{idx}", $"tool_{idx}", $"Tool {idx}"));
        }
    }

    [When(@"CapabilityBelt selects tools for OwnerTrusted authority")]
    public void WhenSelectOwnerTools()
    {
        _selectedTools = _belt!.SelectForTurn(AgentTurnAuthority.OwnerTrusted(), maxLocalSlots: 12);
    }

    [When(@"CapabilityBelt selects tools for SharedRoomOnly ""(.*)"" authority")]
    public void WhenSelectSharedRoomTools(string roomId)
    {
        _selectedTools = _belt!.SelectForTurn(AgentTurnAuthority.SharedRoomOnly(roomId), maxLocalSlots: 12);
    }

    [Then(@"at most (\d+) tools are exposed")]
    public void ThenAtMostTools(int max)
    {
        Assert.NotNull(_selectedTools);
        Assert.True(_selectedTools!.Count <= max, $"Expected <= {max} tools, got {_selectedTools.Count}.");
        Assert.True(_selectedTools.Count > 0);
    }

    [Then(@"(\d+) tools are exposed")]
    public void ThenExactTools(int expected)
    {
        Assert.NotNull(_selectedTools);
        Assert.Equal(expected, _selectedTools!.Count);
    }

    [When(@"""(.*)"" evaluates write tool ""(.*)"" on conversation ""(.*)"" and approves ""Always allow""")]
    public async Task WhenEvaluatesAndApprovesAlways(string _, string toolName, string conv)
    {
        var gate = new ToolExecutionGate((_, c) => _harness!.Get<IToolApprovalPolicy>(IToolApprovalPolicy.Key(c)), _cas);
        var req = new ToolExecutionRequest(
            _brain,
            conv,
            toolName,
            IsWriteOperation: true,
            PreWriteSnapshotPayload: Encoding.UTF8.GetBytes("original-content"));

        _lastToolDecision = await gate.EvaluateAsync(
            req,
            promptAsync: static (_, _, _) => ValueTask.FromResult((true, 2)));
    }

    [When(@"""(.*)"" evaluates write tool ""(.*)"" on conversation ""(.*)"" without a prompt")]
    public async Task WhenEvaluatesWithoutPrompt(string _, string toolName, string conv)
    {
        var gate = new ToolExecutionGate((_, c) => _harness!.Get<IToolApprovalPolicy>(IToolApprovalPolicy.Key(c)), _cas);
        var req = new ToolExecutionRequest(
            _brain,
            conv,
            toolName,
            IsWriteOperation: true,
            PreWriteSnapshotPayload: Encoding.UTF8.GetBytes("original-content-2"));

        _lastToolDecision = await gate.EvaluateAsync(req, promptAsync: null);
    }

    [When(@"""(.*)"" evaluates hard-guarded command ""(.*)"" without a prompt")]
    public async Task WhenEvaluatesHardGuard(string _, string command)
    {
        var gate = new ToolExecutionGate((_, c) => _harness!.Get<IToolApprovalPolicy>(IToolApprovalPolicy.Key(c)), _cas);
        var req = new ToolExecutionRequest(_brain, "conv-1", "shell.exec", Command: command);
        _lastToolDecision = await gate.EvaluateAsync(req, promptAsync: null);
    }

    [When(@"""(.*)"" evaluates tool ""(.*)"" with Stop Ino kill-switch engaged")]
    public async Task WhenEvaluatesKillSwitch(string _, string toolName)
    {
        var gate = new ToolExecutionGate((_, c) => _harness!.Get<IToolApprovalPolicy>(IToolApprovalPolicy.Key(c)), _cas);
        var req = new ToolExecutionRequest(_brain, "conv-1", toolName, IsKillSwitchEngaged: true);
        _lastToolDecision = await gate.EvaluateAsync(req, promptAsync: null);
    }

    [Then(@"the decision is allowed with scope ""(.*)"" and a FastCDC rollback CID")]
    public void ThenDecisionAllowedWithRollback(string expectedScope)
    {
        Assert.NotNull(_lastToolDecision);
        Assert.True(_lastToolDecision!.Allowed);
        Assert.Equal(Enum.Parse<ToolApprovalScope>(expectedScope), _lastToolDecision.GrantedScope);
        Assert.False(string.IsNullOrWhiteSpace(_lastToolDecision.RollbackFastCdcCid));
    }

    [Then(@"the decision is denied with HardGuardTriggered=(.*)")]
    public void ThenDecisionDenied(string expectedHardGuard)
    {
        Assert.NotNull(_lastToolDecision);
        Assert.False(_lastToolDecision!.Allowed);
        Assert.Equal(bool.Parse(expectedHardGuard), _lastToolDecision.HardGuardTriggered);
    }

    [When(@"""(.*)"" spawns a Tier-(\d+) orchestration ""(.*)"" with (\d+) steps")]
    public async Task WhenSpawnsOrchestration(string _, int tier, string goal, int stepCount)
    {
        var steps = Enumerable.Range(1, stepCount).Select(i => $"Step {i}").ToArray();
        var orch = _harness!.Get<IOrchestrator>("index");
        _lastRun = await orch.Spawn(new OrchestrationSpawnRequest(goal, tier, Steps: steps));
    }

    [When(@"""(.*)"" steers the orchestration with action ""(.*)""")]
    public async Task WhenSteersOrchestration(string _, string action)
    {
        var orch = _harness!.Get<IOrchestrator>("index");
        _lastRun = await orch.Steer(_lastRun!.RunId, new OrchestrationSteerRequest(action));
    }

    [Then(@"IOrchestrator\.Get returns phase ""(.*)"" with all (\d+) steps preserved")]
    public async Task ThenOrchestratorReturnsPhase(string expectedPhase, int expectedSteps)
    {
        var orch = _harness!.Get<IOrchestrator>("index");
        var fetched = await orch.Get(_lastRun!.RunId);
        Assert.NotNull(fetched);
        Assert.Equal(expectedPhase, fetched!.Phase);
        Assert.Equal(expectedSteps, fetched.Steps.Length);
    }

    [When(@"""(.*)"" runs RunEgmReview on the orchestration")]
    public async Task WhenRunsEgmReview(string _)
    {
        var orch = _harness!.Get<IOrchestrator>("index");
        _lastEgm = await orch.RunEgmReview(_lastRun!.RunId);
    }

    [Then(@"EgmReviewReportDto returns all (\d+) Goldfish lens scores")]
    public void ThenEgmReturnsLenses(int expectedCount)
    {
        Assert.NotNull(_lastEgm);
        Assert.True(_lastEgm!.Passed);
        Assert.Equal(expectedCount, _lastEgm.Lenses.Length);
    }

    public async ValueTask DisposeAsync()
    {
        FakeDecisionGateNeuron.NextFastPathReply = null;
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeProviderFactory : IProviderChatClientFactory
    {
        public int CallCount { get; private set; }

        public Task<(IChatClient Client, string ModelId)> CreateAsync(ModelRole role, AI.Models.ModelId? explicitModel, CancellationToken ct = default)
        {
            CallCount++;
            IChatClient client = new EchoChatClient();
            return Task.FromResult((client, explicitModel?.Value ?? "fake-model"));
        }

        private sealed class EchoChatClient : IChatClient
        {
            public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
                => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "fake-reply")));

            public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
                IEnumerable<ChatMessage> messages,
                ChatOptions? options = null,
                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                await Task.CompletedTask;
                yield return new ChatResponseUpdate(ChatRole.Assistant, "fake-reply");
            }

            public object? GetService(Type serviceType, object? serviceKey = null) => null;

            public void Dispose() { }
        }
    }
}

[Orleans.GrainType("test.assistant.fake-decision-gate")]
internal sealed class FakeDecisionGateNeuron : Neuron, IDecisionGate
{
    public static string? NextFastPathReply { get; set; }

    public Task<GiTurnReceipt> EvaluateTurnAsync(string conversationId, string agentHandle, string prompt, CancellationToken ct = default)
        => Task.FromResult(new GiTurnReceipt(
            TurnId: Guid.NewGuid().ToString("N"),
            Allowed: !string.IsNullOrWhiteSpace(NextFastPathReply),
            Reason: NextFastPathReply));
}
