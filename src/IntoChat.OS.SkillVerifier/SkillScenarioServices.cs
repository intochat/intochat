using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Scripting;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.SkillVerifier;

internal static class SkillScenarioServices
{
    internal sealed class ScenarioOsBox
    {
        public TestOS? Os { get; set; }
    }

    public static ServiceProvider Build(IRoslynSandboxBridge? roslynBridge = null)
    {
        var box = new ScenarioOsBox();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new KeyValuePair<string, string?>(IntoChatOSNames.HomeKey, ":memory:"),
                new KeyValuePair<string, string?>(IntoChatOSNames.TopologyKey, IntoChatOSNames.TopologyCloud),
            ])
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(box);
        if (roslynBridge is not null)
        {
            services.AddSingleton(roslynBridge);
        }

        AIModule.ConfigureServices(services, config);
        AppsModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        ReplaceTestOverrides(services, box);
        return services.BuildServiceProvider();
    }

    private static void ReplaceTestOverrides(IServiceCollection services, ScenarioOsBox box)
    {
        services.RemoveAll<IConversationTurnRouter>();
        services.RemoveAll<IModelInference>();
        services.RemoveAll<IChatClient>();
        services.AddSingleton<IChatClient>(DeterministicScenarioChatClient.Instance);
        services.RemoveAll<EdgeAuthority>();
        services.AddSingleton(_ => box.Os!.Edge);
        services.RemoveAll<INeuronProxies>();
        services.AddSingleton(_ => box.Os!.Proxies);
        services.RemoveAll<NeuronSurface>();
        services.AddSingleton(_ => CreateNeuronSurface(box));
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
        services.AddSingleton<ISimulatedScriptRunner>(new SimulationScriptRunner());
        services.AddSingleton(new ConversationDefaults("ino"));
        services.TryAddSingleton(TimeProvider.System);
    }

    private static NeuronSurface CreateNeuronSurface(ScenarioOsBox box)
    {
        var compiled = new CompiledTypes([typeof(AIModule).Assembly, typeof(AppsModule).Assembly]);
        var observer = new ScenarioObserver(compiled.Entries);
        return new NeuronSurface(
            box.Os!.Proxies,
            observer,
            new NeuronTypeSearch(observer, [], null),
            callers: new ScenarioCallerAmbient(box));
    }

    private sealed class ScenarioCallerAmbient(ScenarioOsBox box) : ICallerAmbient
    {
        public Caller? Current => box.Os?.Edge.Current;
    }

    private sealed class ScenarioObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);
    }

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static NoopSecretRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}

internal sealed class HttpRoslynSandboxBridge(HttpClient httpClient, string? enrollKey) : IRoslynSandboxBridge
{
    public static IRoslynSandboxBridge FromConfiguration(IHttpClientFactory factory, IConfiguration config)
    {
        var sandboxUrl = config["SKILL_VERIFIER_SANDBOX_URL"] ?? config["SANDBOX_URL"];
        var client = factory.CreateClient("SkillVerifierSandbox");
        if (!string.IsNullOrWhiteSpace(sandboxUrl) && Uri.TryCreate(sandboxUrl, UriKind.Absolute, out var uri))
        {
            client.BaseAddress = uri;
        }

        return new HttpRoslynSandboxBridge(client, config["SANDBOX_ENROLL_KEY"]);
    }

    public async Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
        string operation,
        TRequest request,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        if (httpClient.BaseAddress is null)
        {
            throw new InvalidOperationException($"Roslyn operation '{operation}' requires SKILL_VERIFIER_SANDBOX_URL or SANDBOX_URL.");
        }

        return await PostJsonAsync($"/roslyn/{operation}", request, requestTypeInfo, responseTypeInfo, ct).ConfigureAwait(false);
    }

    public async Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
    {
        if (httpClient.BaseAddress is null)
        {
            throw new InvalidOperationException("Behavior compilation requires SKILL_VERIFIER_SANDBOX_URL or SANDBOX_URL.");
        }

        return await PostJsonAsync(
            "/compiler/compile",
            request,
            SandboxWireJsonContext.Default.CompileScriptWireRequest,
            SandboxWireJsonContext.Default.CompileScriptWireResponse,
            ct).ConfigureAwait(false);
    }

    private async Task<TResponse> PostJsonAsync<TRequest, TResponse>(
        string path,
        TRequest request,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(request, requestTypeInfo), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrEmpty(enrollKey))
        {
            message.Headers.TryAddWithoutValidation("X-Sandbox-Enroll-Key", enrollKey);
        }

        using var response = await httpClient.SendAsync(message, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(responseTypeInfo, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Sandbox '{path}' returned null JSON.");
    }
}
