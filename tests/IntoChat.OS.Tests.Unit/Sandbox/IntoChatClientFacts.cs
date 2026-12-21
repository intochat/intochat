using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Sandbox;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Sandbox;

[NeuronAlias("sample.slot"), DefaultNeuronType("sample.slot"), DefaultNeuronKey("default")]
public interface ISampleSlotContract
{
    Task<string> EchoAsync(string text, CancellationToken cancellationToken = default);
    Task PingAsync(CancellationToken cancellationToken = default);
}

[Signal("sample.signal")]
public sealed record SampleSandboxSignal(string Status) : Signal;

public sealed class IntoChatClientFacts
{
    private static readonly Uri KernelUri = new("http://kernel.test:8080", UriKind.Absolute);

    [Fact]
    public void AppLoadContextAdmitsModuleContractsButNoModuleImplementation()
    {
        var modules = Directory.EnumerateFiles(AppContext.BaseDirectory, "IntoChat.OS.Modules.*.dll")
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Contains("IntoChat.OS.Modules.Infrastructure", modules);
        Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.Contracts"));

        var wrong = modules.Where(name => AppLoadContext.IsAssemblyAllowed(name) != ShouldAdmit(name))
            .Select(name => $"{name}: {(AppLoadContext.IsAssemblyAllowed(name) ? "admitted" : "refused")}")
            .ToArray();
        Assert.True(wrong.Length == 0, string.Join(Environment.NewLine, wrong));

        static bool ShouldAdmit(string name)
            => name.EndsWith(".Contracts", StringComparison.Ordinal) && !name.StartsWith("IntoChat.OS.Modules.Identity", StringComparison.Ordinal);
    }

    [Fact]
    public void AppLoadContextRefusesComponentAssemblies()
    {
        var components = Directory.EnumerateFiles(AppContext.BaseDirectory, "IntoChat.Components.*.dll")
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Contains("IntoChat.Components.Aspire", components);

        foreach (var name in components)
        {
            Assert.False(AppLoadContext.IsAssemblyAllowed(name), $"{name} is admitted to the sandbox");
        }
        Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.Aspire.Contracts"));
        Assert.False(AppLoadContext.IsAssemblyAllowed("IntoChat.Aspire"));
        Assert.False(AppLoadContext.IsAssemblyAllowed("IntoChat.Aspire.Contracts.Extra"));
        Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.Mesh.Contracts"));
        Assert.False(AppLoadContext.IsAssemblyAllowed("IntoChat.Mesh"));
        Assert.False(AppLoadContext.IsAssemblyAllowed("IntoChat.Mesh.Contracts.Extra"));
        Assert.False(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.Modules.Infrastructure"));
    }

    [Fact]
    public void AppLoadContextRefusesTheAssemblyHoldingTheActivationHook()
        => Assert.False(AppLoadContext.IsAssemblyAllowed(typeof(IntoChat.OS.Host.Modules.OsModule).Assembly.GetName().Name));

    [Fact]
    public void AppLoadContextAllowsContractsAndRefusesForbiddenHostAssemblies()
    {
        var alc = new AppLoadContext("test-sandbox-alc");
        try
        {
            var osAssembly = alc.LoadFromAssemblyName(new AssemblyName("IntoChat.OS.Contracts"));
            Assert.Same(typeof(IntoChat.OS.Code).Assembly, osAssembly);

            Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.Contracts"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.UI"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.Modules.AI.Contracts"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.Modules.Catalog.Contracts"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("IntoChat.OS.Modules.Shell.Contracts"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("DigitalBrain"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("DigitalBrain.UI"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("Microsoft.Extensions.Logging.Abstractions"));
            Assert.True(AppLoadContext.IsAssemblyAllowed("System.Runtime"));

            string[] forbidden =
            [
                "System.Diagnostics.Process",
                "System.Net.Http",
                "Microsoft.AspNetCore.Http",
                "IntoChat.OS.Kernel",
                "IntoChat.OS.Modules.Identity",
                "IntoChat.OS.Modules.Identity.Contracts",
                "IntoChat.OS.Modules.Infrastructure",
                "IntoChat.OS.Modules.Plugins",
                "IntoChat.OS.Modules.Roslyn",
                "IntoChat.OS.Modules.AI",
                "IntoChat.OS.Modules.Catalog",
                "IntoChat.OS.Modules.Workspace",
                "IntoChat.OS.Modules.Contracts",
                "IntoChat.OS.Modules.Infrastructure.Contracts.Extra",
                "IntoChat.OS.AppHost",
                "DigitalBrain.Runtime.Orleans",
                "DigitalBrain.Identity",
            ];

            foreach (var name in forbidden)
            {
                Assert.False(AppLoadContext.IsAssemblyAllowed(name));
                Assert.Throws<FileLoadException>(() => alc.LoadFromAssemblyName(new AssemblyName(name)));
            }
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void AppLoadContextLoadsTheAiAndPluginsContractsAndBindsForwardedAiContracts()
    {
        var alc = new AppLoadContext("test-sandbox-ai-contracts");
        try
        {
            var ai = alc.LoadFromAssemblyName(new AssemblyName("IntoChat.OS.Modules.AI.Contracts"));
            Assert.Same(typeof(IntoChat.OS.Modules.Devices.IDevice).Assembly, ai);
            Assert.Same(typeof(IntoChat.OS.Modules.Web.IWebSearch).Assembly, alc.LoadFromAssemblyName(new AssemblyName("IntoChat.OS.Modules.Plugins.Contracts")));

            Assert.Same(typeof(IntoChat.OS.Modules.AI.Models.IModelInference), ai.GetType("IntoChat.OS.Modules.AI.Models.IModelInference", throwOnError: true));
            Assert.Same(
                typeof(IntoChat.OS.Modules.AI.Models.IModelInference),
                Type.GetType("IntoChat.OS.Modules.AI.Models.IModelInference, IntoChat.OS.Modules.AI.Contracts", throwOnError: true));
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public async Task IntoChatClientImplementsPureIBrainOverHttpAndMapsForbiddenToUnauthorized()
    {
        var ct = TestContext.Current.CancellationToken;
        var denyGmail = false;
        var handler = new StubHttpMessageHandler(request =>
        {
            var path = request.Uri.AbsolutePath;
            if (path == "/edge/sandbox/invoke")
            {
                var invoke = JsonSerializer.Deserialize<SandboxInvokeRequest>(request.Body, JsonSerializerOptions.Web)!;
                if (invoke.Contract == "sample.slot" && invoke.Method == nameof(ISampleSlotContract.EchoAsync))
                {
                    var args = JsonSerializer.Deserialize<string[]>(invoke.ArgsJson, JsonSerializerOptions.Web)!;
                    return JsonResponse(new SandboxInvokeResponse(JsonSerializer.Serialize($"{invoke.Slot}:{args[0]}", JsonSerializerOptions.Web)));
                }

                if (invoke.Contract == "sample.slot" && invoke.Method == nameof(ISampleSlotContract.PingAsync))
                {
                    return JsonResponse(new SandboxInvokeResponse(null));
                }

                if (invoke.Contract == "gmail")
                {
                    if (denyGmail)
                    {
                        return new HttpResponseMessage(HttpStatusCode.Forbidden)
                        {
                            Content = new StringContent(
                                JsonSerializer.Serialize(new SandboxInvokeResponse(null, "Missing grant for gmail."), JsonSerializerOptions.Web),
                                Encoding.UTF8,
                                "application/json"),
                        };
                    }

                    var result = GmailInboxResult.FromFailure(new GmailFailure("not_connected", "Connect Gmail.", []));
                    return JsonResponse(new SandboxInvokeResponse(JsonSerializer.Serialize(result, JsonSerializerOptions.Web)));
                }
            }

            if (path == "/edge/sandbox/signals")
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        IBrain brain = new IntoChatClient("brain-1", "sample-app", KernelUri, "secret-token", httpClient, NullLogger.Instance);

        var defaultProxy = brain.Get<ISampleSlotContract>();
        Assert.Equal("default:hi", await defaultProxy.EchoAsync("hi", ct));

        var keyedProxy = brain.Get<ISampleSlotContract>("custom-slot");
        Assert.Equal("custom-slot:hello", await keyedProxy.EchoAsync("hello", ct));
        await keyedProxy.PingAsync(ct);

        var idProxy = brain.Get<ISampleSlotContract>(new NeuronId(new BrainId("brain-1"), "sample.slot", "explicit-id"));
        Assert.Equal("explicit-id:yo", await idProxy.EchoAsync("yo", ct));

        var gmail = brain.Get<IGmail>("connection/gmail/inbox");
        Assert.IsAssignableFrom<DispatchProxy>(gmail);
        var gmailResult = await gmail.ReadInbox(new GmailInboxRequest(5), ct);
        Assert.Equal("not_connected", gmailResult.Failure!.Code);

        denyGmail = true;
        var unauthorized = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gmail.ReadInbox(new GmailInboxRequest(5), ct));
        Assert.Contains("Missing grant", unauthorized.Message, StringComparison.Ordinal);

        await brain.Publish(new SampleSandboxSignal("ok"), ct);

        Assert.All(handler.Requests, req =>
        {
            Assert.Equal("secret-token", req.AppToken);
            Assert.Equal("brain-1", req.BrainId);
            Assert.Equal("sample-app", req.AppKey);
        });

        var signalCall = Assert.Single(handler.Requests, r => r.Uri.AbsolutePath == "/edge/sandbox/signals");
        var signalPayload = JsonSerializer.Deserialize<SandboxSignalRequest>(signalCall.Body, JsonSerializerOptions.Web)!;
        Assert.Equal("sample.signal", signalPayload.SignalName);
        Assert.Contains("ok", signalPayload.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AppSandboxHostExecutesTopLevelIBrainScriptAwaitsBodyBeforeReturningAndHotReloads()
    {
        var ct = TestContext.Current.CancellationToken;
        var invokedArgs = new List<string>();
        var bodyFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.Uri.AbsolutePath == "/edge/sandbox/invoke")
            {
                var invoke = JsonSerializer.Deserialize<SandboxInvokeRequest>(request.Body, JsonSerializerOptions.Web)!;
                invokedArgs.Add(invoke.ArgsJson);
                bodyFinished.TrySetResult();
                return JsonResponse(new SandboxInvokeResponse("null"));
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(handler);
        var host = new AppSandboxHost(httpClient, KernelUri, NullLogger<AppSandboxHost>.Instance);

        const string scriptV1 = """
            using DigitalBrain;
            using IntoChat.OS.Modules.Flutter.Conversations;

            var conv = Brain.Get<IConversation>("worker-slot");
            await foreach (var ev in Brain.On<LocalSampleSignal>(ct: ct))
            {
                if (ev.Signal.Status == "boom")
                {
                    throw new InvalidOperationException("boom-from-script");
                }

                await Task.Yield();
                await conv.PostReply("bot", "v1:" + ev.Signal.Status, ct: ct);
            }

            [Signal("sample.signal")]
            public sealed record LocalSampleSignal(string Status) : Signal;
            """;

        const string scriptV2 = """
            using DigitalBrain;
            using IntoChat.OS.Modules.Flutter.Conversations;

            var conv = Brain.Get<IConversation>("worker-slot");
            await foreach (var ev in Brain.On<LocalSampleSignal>(ct: ct))
            {
                await conv.PostReply("bot", "v2:" + ev.Signal.Status, ct: ct);
            }

            [Signal("sample.signal")]
            public sealed record LocalSampleSignal(string Status) : Signal;
            """;

        var compiler = new AppPackageCompiler();
        var compiledV1 = compiler.CompileBehaviorScript("sample-behavior", scriptV1);
        Assert.True(compiledV1.Succeeded, string.Join(Environment.NewLine, compiledV1.Errors));
        var compiledV2 = compiler.CompileBehaviorScript("sample-behavior", scriptV2);
        Assert.True(compiledV2.Succeeded, string.Join(Environment.NewLine, compiledV2.Errors));

        try
        {
            var settingsJson = JsonSerializer.Serialize(new { signals = compiledV1.Capabilities.SubscribedSignals }, JsonSerializerOptions.Web);
            var deployV1 = await host.DeployAsync(
                new DeployAppRequest(
                    BrainId: "brain-42",
                    AppKey: "script.sample-behavior",
                    Version: "1.0.0",
                    Digest: compiledV1.Capabilities.Sha256,
                    AssemblyBase64: Convert.ToBase64String(compiledV1.AssemblyBytes),
                    SettingsJson: settingsJson,
                    KernelUrl: KernelUri.ToString(),
                    AppToken: "app-token-42"),
                ct);

            Assert.Equal(1, host.LoadedAppCount);
            Assert.Contains("sample.signal", deployV1.Signals);

            // DispatchAsync must NOT return before the script's await foreach body finishes calling EchoAsync.
            var dispatchOk = await host.DispatchAsync(
                new DispatchAppRequest(
                    BrainId: "brain-42",
                    AppKey: "script.sample-behavior",
                    Kind: "signal",
                    Name: "sample.signal",
                    PayloadJson: "{\"status\":\"healthy\"}"),
                ct);

            Assert.True(dispatchOk.Handled);
            Assert.Null(dispatchOk.Error);
            Assert.True(bodyFinished.Task.IsCompleted, "DispatchAsync returned before script body finished executing!");
            Assert.Contains(invokedArgs, arg => arg.Contains("v1:healthy", StringComparison.Ordinal));

            // When the script body throws, DispatchAsync surfaces the error so BehaviorHostNeuron never ACKs the cursor.
            var dispatchBoom = await host.DispatchAsync(
                new DispatchAppRequest(
                    BrainId: "brain-42",
                    AppKey: "script.sample-behavior",
                    Kind: "signal",
                    Name: "sample.signal",
                    PayloadJson: "{\"status\":\"boom\"}"),
                ct);

            Assert.True(dispatchBoom.Handled);
            Assert.Contains("boom-from-script", dispatchBoom.Error, StringComparison.Ordinal);

            // Hot-reload drains v1, unloads its AppLoadContext, and starts v2 cleanly.
            var deployV2 = await host.DeployAsync(
                new DeployAppRequest(
                    BrainId: "brain-42",
                    AppKey: "script.sample-behavior",
                    Version: "1.0.1",
                    Digest: compiledV2.Capabilities.Sha256,
                    AssemblyBase64: Convert.ToBase64String(compiledV2.AssemblyBytes),
                    SettingsJson: settingsJson,
                    KernelUrl: KernelUri.ToString(),
                    AppToken: "app-token-42"),
                ct);

            Assert.Equal("1.0.1", deployV2.Version);
            Assert.Equal(1, host.LoadedAppCount);

            var dispatchV2 = await host.DispatchAsync(
                new DispatchAppRequest(
                    BrainId: "brain-42",
                    AppKey: "script.sample-behavior",
                    Kind: "signal",
                    Name: "sample.signal",
                    PayloadJson: "{\"status\":\"reloaded\"}"),
                ct);

            Assert.True(dispatchV2.Handled);
            Assert.Null(dispatchV2.Error);
            Assert.Contains(invokedArgs, arg => arg.Contains("v2:reloaded", StringComparison.Ordinal));

            var unload = await host.UnloadAsync("brain-42", "script.sample-behavior", ct);
            Assert.True(unload.Unloaded);
            Assert.Equal(0, host.LoadedAppCount);
        }
        finally
        {
            if (host.LoadedAppCount > 0)
            {
                await host.UnloadAsync("brain-42", "script.sample-behavior", ct);
            }
        }
    }

    private static HttpResponseMessage JsonResponse<T>(T value)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };

    private sealed record CapturedHttpRequest(
        Uri Uri,
        string Body,
        string? AppToken,
        string? BrainId,
        string? AppKey);

    private sealed class StubHttpMessageHandler(Func<CapturedHttpRequest, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<CapturedHttpRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            var captured = new CapturedHttpRequest(
                request.RequestUri!,
                body,
                request.Headers.TryGetValues("X-App-Token", out var t) ? t.FirstOrDefault() : null,
                request.Headers.TryGetValues("X-Brain-Id", out var b) ? b.FirstOrDefault() : null,
                request.Headers.TryGetValues("X-App-Key", out var a) ? a.FirstOrDefault() : null);

            Requests.Add(captured);
            return responder(captured);
        }
    }
}
