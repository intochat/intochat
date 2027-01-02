using IntoChat.Software.Assistant.Contracts;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Assistant.Specs;

public sealed class ScriptedChatClient(params ChatResponseUpdate[] updates) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(updates.Select(u => u.Text)))));

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var u in updates)
        {
            await Task.Yield();
            yield return u;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

internal sealed class FakeLocalInferenceDiscovery(ModelDescriptorDto[] ollamaModels) : ILocalInferenceDiscovery
{
    private static readonly Uri DefaultOllama = new("http://127.0.0.1:11434/");

    public Task<LocalDiscoverySnapshot> DiscoverAsync(
        string? ollamaEndpointOverride = null,
        bool forceRefresh = false,
        CancellationToken ct = default)
        => Task.FromResult(new LocalDiscoverySnapshot(
            Ollama: new LocalRuntimeStatusDto("ollama", "Ollama Local", "http://127.0.0.1:11434", ollamaModels.Length > 0, ollamaModels),
            LlamaCpp: new LocalRuntimeStatusDto("llamacpp", "On-Device Local (llama.cpp)", "", false, []),
            OllamaUri: DefaultOllama,
            CapturedUtc: TimeProvider.System.GetUtcNow()));
}

internal sealed class RecordingChatClient(IChatClient inner, Action<ChatOptions?> record) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        record(options);
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        record(options);
        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }
}

internal sealed class ModelListHandler(string[] modelIds, string[]? capabilities = null, string? health = null, bool isSilent = false) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (isSilent) { throw new HttpRequestException("Nothing answers."); }
        if (request.RequestUri!.AbsolutePath == "/cluster/health")
        {
            return Task.FromResult(health is not null
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(health) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }

        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"data":[{{string.Join(',', modelIds.Select(id => $$"""{"id":"{{id}}","capabilities":[{{string.Join(',', (capabilities ?? []).Select(static c => $"\"{c}\""))}}]}"""))}}]}"""),
        });
    }
}

internal sealed record ModelRequest(string Host, string Model, bool HasTools);

/// <summary>Stands in for every model server: notes what each chat request asks for and answers "pong".</summary>
internal sealed class ModelServerHandler(List<ModelRequest> requests) : HttpMessageHandler
{
    private const string Answer = """
        data: {"id":"c-1","object":"chat.completion.chunk","created":0,"model":"any","choices":[{"index":0,"delta":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}

        data: [DONE]


        """;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var hasTools = body.RootElement.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0;
        requests.Add(new ModelRequest(request.RequestUri!.Host, body.RootElement.GetProperty("model").GetString()!, hasTools));
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(Answer, Encoding.UTF8, "text/event-stream"),
        };
    }
}

internal sealed class FakeProviderChatClientFactory : IProviderChatClientFactory
{
    public bool ThrowNoProvider { get; set; }
    public string ModelId { get; set; } = "openrouter/auto";
    public ChatOptions? LastOptions { get; private set; }
    public ChatResponseUpdate[] Updates { get; set; } =
    [
        new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent("Analyzing prompt...")]),
        new ChatResponseUpdate(ChatRole.Assistant, "Hello from auto-routed model!"),
    ];

    public Task<(IChatClient Client, string ModelId)> CreateAsync(
        BrainId brain,
        ModelRole role,
        ModelId? explicitModel,
        ProviderRouterSnapshotDto? routerSnapshot,
        CancellationToken ct = default)
    {
        if (ThrowNoProvider)
        {
            throw new NoProviderConfiguredException();
        }

        return Task.FromResult<(IChatClient, string)>((new RecordingChatClient(new ScriptedChatClient(Updates), o => LastOptions = o), explicitModel?.Value ?? ModelId));
    }
}

public sealed class AssistantWorld : IAsyncDisposable
{
    private SoftwareTestHarness<AssistantSoftware>? _host;

    internal FakeProviderChatClientFactory ClientFactory { get; } = new();
    public AiAskResult? LastResult { get; set; }
    public ToolApprovalStatus? LastApproval { get; set; }
    public OrchestrationRunDto? ActiveRun { get; set; }

    internal const string CustomOpenAiHost = "models.example.test";
    internal const string ClusterHost = "cluster.example.test";

    /// <summary>Where the assistant looks for the Antigravity program. Empty by default: a spec never starts the real one.</summary>
    internal string AntigravitySearchPath { get; set; } = string.Empty;
    internal bool CommandLineProviders { get; set; } = true;
    internal bool UseRealClients { get; set; }
    internal ModelDescriptorDto[] OllamaModels { get; set; } = [];
    internal string[] CustomOpenAiModels { get; set; } = [];
    internal bool CustomOpenAiIsSavedInSettings { get; set; }

    /// <summary>What a connected IntoChat cluster lists. Empty by default: no cluster is connected.</summary>
    internal string[] ClusterModels { get; set; } = [];
    internal string[] ClusterModelCapabilities { get; set; } = [];

    /// <summary>What the cluster's health page says. Null when the server has none.</summary>
    internal string? ClusterHealth { get; set; }
    internal bool ClusterIsSilent { get; set; }

    /// <summary>What the real model clients sent.</summary>
    internal List<ModelRequest> ModelRequests { get; } = [];

    public async Task BootAsync()
    {
        if (_host is not null)
        {
            return;
        }

        _host = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                if (!UseRealClients)
                {
                    services.Replace(ServiceDescriptor.Singleton<IProviderChatClientFactory>(ClientFactory));
                }

                services.Replace(ServiceDescriptor.Singleton<ILocalInferenceDiscovery>(new FakeLocalInferenceDiscovery(OllamaModels)));
                services.Replace(ServiceDescriptor.Singleton(new AntigravityCliDiscovery(TimeProvider.System, AntigravitySearchPath)));
                var modelList = Egress.InvokerClient(new ModelListHandler(CustomOpenAiModels), disposeHandler: true);
                services.Replace(ServiceDescriptor.Singleton(new OpenAiModelDiscovery(new OpenAiHttpClient(modelList), new OpenAiCompatibleHttpClient(modelList), TimeProvider.System)));
                var clusterList = Egress.InvokerClient(new ModelListHandler(ClusterModels, ClusterModelCapabilities, ClusterHealth, ClusterIsSilent), disposeHandler: true);
                services.Replace(ServiceDescriptor.Singleton(new IntoChatClusterDiscovery(new IntoChatInferenceHttpClient(clusterList), TimeProvider.System, SovereignHome.ResolveForProcess())));
                HttpClient ModelServer(string? address = null)
                    => Egress.InvokerClient(new ModelServerHandler(ModelRequests), disposeHandler: true, address is null ? null : new Uri(address));
                services.Replace(ServiceDescriptor.Singleton(new OpenRouterHttpClient(ModelServer("https://openrouter.ai/api/v1/"))));
                services.Replace(ServiceDescriptor.Singleton(new OpenAiHttpClient(ModelServer("https://api.openai.com/v1/"))));
                services.Replace(ServiceDescriptor.Singleton(new OpenAiCompatibleHttpClient(ModelServer())));
                services.Replace(ServiceDescriptor.Singleton(new IntoChatInferenceHttpClient(ModelServer())));
                services.Configure<AssistantOptions>(o =>
                {
                    o.EnableSystemOneFastPath = false;
                    o.EnableCommandLineProviders = CommandLineProviders;
                    o.OpenAiEndpoint = CustomOpenAiModels.Length > 0 && !CustomOpenAiIsSavedInSettings ? new Uri($"https://{CustomOpenAiHost}/v1/") : null;
                    o.IntoChatEndpoint = ClusterModels.Length > 0 ? new Uri($"https://{ClusterHost}/v1/") : null;
                });
            });
        if (CustomOpenAiIsSavedInSettings)
        {
            await Models.SetOpenAiEndpointAsync($"https://{CustomOpenAiHost}/v1");
        }
    }

    public IAiAsk AskGrain(string conversationId = "c-1")
        => _host!.Brain.Get<IAiAsk>(Internal.Assistant.KeyFor(ChatDefaults.DefaultAgentId, conversationId));

    internal IProviderChatClientFactory Clients => _host!.Services.GetRequiredService<IProviderChatClientFactory>();

    public IToolApprovalPolicy ToolPolicy(string conversationId = "c-1")
        => _host!.Brain.Get<IToolApprovalPolicy>(IToolApprovalPolicy.Key(conversationId));

    public IOrchestrator Orchestrator => _host!.Brain.Get<IOrchestrator>("index");

    public IModelRegistry Models => _host!.Brain.Get<IModelRegistry>(new NeuronId(new BrainId("owner"), IModelRegistry.TypeName, IModelRegistry.DefaultKey));

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
