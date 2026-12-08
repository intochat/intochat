using IntoChat.OS.Modules.Apps.Flows;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Modules.Devices.Tests.Unit.Link;

public sealed class DeviceWorkerFacts
{
    [Fact]
    public async Task DeviceWorkerModelReportingStreamingCapabilitiesAndLogRedaction()
    {
        await ReadyModelsAreReportedOnConnectAndWhenAnInstallBecomesReady();
        await AJobRunsOnTheLocalRuntimeAndStreamsNdjson();
        await AJobForAModelThatIsNotReadyIsRefusedOnTheStream();
        await NoPromptTextIsLogged();
        await IdleWhenNotJoined();
        await EveryCapabilityRoundTripsAndUnservedCapabilitiesAreRefusedOnTheTunnel();
        await AMalformedPayloadIsAnsweredAsAFailedCall();
        await ACallTheRelayNoLongerHoldsIsDroppedWithoutReExecution();
    }

    private static async Task ReadyModelsAreReportedOnConnectAndWhenAnInstallBecomesReady()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"]);

        await harness.Worker.Tick(ct);
        Assert.NotNull(harness.Server.LastReport);
        Assert.Equal(["qwen2.5-coder:14b"], harness.Server.LastReport!.Models.Select(static m => m.Id));

        harness.Runtime.AddInstalled("llama3.2:3b");
        harness.Worker.NotifyInstallChanged(new InstallChanged(new ModelId("llama3.2:3b"), InstallState.Ready, 100));

        await harness.Worker.Tick(ct);
        Assert.Equal(2, harness.Server.LastReport!.Models.Length);
        Assert.Contains(harness.Server.LastReport!.Models, m => m.Id == "llama3.2:3b");
    }

    private static async Task AJobRunsOnTheLocalRuntimeAndStreamsNdjson()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"], runtimeAnswers: ["he", "llo"]);
        var parentTraceId = ActivityTraceId.CreateRandom();
        var parentSpanId = ActivitySpanId.CreateRandom();
        var traceParent = $"00-{parentTraceId}-{parentSpanId}-01";

        harness.Server.Enqueue(new DeviceChatJob(
            "j1",
            "qwen2.5-coder:14b",
            [new DeviceMessage("user", "hi")],
            Temperature: 0.2f,
            MaxOutputTokens: 128,
            TraceParent: traceParent));

        await harness.Worker.Tick(ct);

        var chunks = harness.Server.Stream("j1");
        Assert.Equal(["he", "llo", null], chunks.Select(static c => c.Delta));
        Assert.True(chunks.Last().Done);
        Assert.Null(chunks.Last().Error);
        Assert.Equal(4, chunks.Last().InputTokens);
        Assert.Equal(7, chunks.Last().OutputTokens);
        Assert.Equal(parentTraceId.ToString(), harness.Runtime.LastTraceId);

        // The envelope numbers every line and marks only the last one done.
        var envelope = harness.Server.Tunnel.Chunks("j1");
        Assert.Equal([0L, 1L, 2L], envelope.Select(static c => c.Seq));
        Assert.Equal([false, false, true], envelope.Select(static c => c.Done));
        Assert.All(envelope, static c => Assert.Null(c.Error));
    }

    private static async Task AJobForAModelThatIsNotReadyIsRefusedOnTheStream()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"]);
        harness.Server.Enqueue(new DeviceChatJob(
            "j-missing",
            "llama3.2:3b",
            [new DeviceMessage("user", "hi")],
            null,
            null,
            null));

        await harness.Worker.Tick(ct);

        var chunk = Assert.Single(harness.Server.Stream("j-missing"));
        Assert.Equal("not-ready", chunk.Error);
        Assert.True(chunk.Done);
        Assert.Equal(0, harness.Runtime.ChatCalls);
    }

    private static async Task NoPromptTextIsLogged()
    {
        var ct = TestContext.Current.CancellationToken;
        const string secretPrompt = "super-private-prompt-hi";
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"], runtimeAnswers: ["hello-secret-answer"]);
        harness.Server.Enqueue(new DeviceChatJob(
            "j-log",
            "qwen2.5-coder:14b",
            [new DeviceMessage("user", secretPrompt)],
            null,
            null,
            null));

        await harness.Worker.Tick(ct);

        Assert.NotEmpty(harness.Logs);
        Assert.All(harness.Logs, line =>
        {
            Assert.DoesNotContain(secretPrompt, line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("hello-secret-answer", line, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static async Task IdleWhenNotJoined()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"], joined: false);

        await harness.Worker.Tick(ct);

        Assert.Empty(harness.Server.RequestPaths);
    }

    private static async Task EveryCapabilityRoundTripsAndUnservedCapabilitiesAreRefusedOnTheTunnel()
    {
        foreach (var (capability, streaming) in new[]
        {
            (RemoteSynapseCapabilities.Chat, false),
            (RemoteSynapseCapabilities.Chat, true),
            (RemoteSynapseCapabilities.Sandbox, false),
            (RemoteSynapseCapabilities.Sandbox, true),
            (RemoteSynapseCapabilities.Engineering, false),
            (RemoteSynapseCapabilities.Engineering, true),
            (RemoteSynapseCapabilities.PcResource, false),
        })
        {
            await VerifyCapabilityRoundTrip(capability, streaming);
        }

        foreach (var streaming in new[] { false, true })
        {
            await VerifyUnservedCapabilityRefused(streaming);
        }
    }

    private static async Task VerifyCapabilityRoundTrip(string capability, bool streaming)
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true, initialAllowConnectedEngineering: true);
        consent.SetAllowWindowsFolderGateway(true);
        var sandbox = new FakeStreamingSandboxExecutor(
            chunks:
            [
                new SandboxStreamChunk(Stdout: "sandbox out\n"),
                new SandboxStreamChunk(Done: true, Result: new ConnectedSandboxResponse(true, "{\"streamed\":true}", null, null)),
            ]);
        var engineering = new FakeStreamingEngineeringExecutor();
        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            runtimeAnswers: ["a", "b"],
            localSandbox: sandbox,
            consentStore: consent,
            resourceConsent: consent,
            localResourceExecutor: new FakeLocalResourceExecutor(),
            engineeringConsent: consent,
            localEngineeringExecutor: engineering);
        Assert.Equal(
            [RemoteSynapseCapabilities.Chat, RemoteSynapseCapabilities.Engineering, RemoteSynapseCapabilities.PcResource, RemoteSynapseCapabilities.Sandbox],
            harness.Worker.ServedCapabilities.Order(StringComparer.Ordinal));

        var tunnel = harness.Server.Tunnel;
        const string id = "rt-1";
        switch (capability)
        {
            case RemoteSynapseCapabilities.Chat:
                tunnel.EnqueueChat(NewChatJob(id), streaming);
                break;
            case RemoteSynapseCapabilities.Sandbox:
                tunnel.EnqueueSandbox(NewSandboxJob(id), streaming);
                break;
            case RemoteSynapseCapabilities.Engineering:
                tunnel.EnqueueEngineering(NewEngineeringJob(id), streaming);
                break;
            default:
                tunnel.EnqueueResource(NewResourceJob(id), streaming);
                break;
        }

        await harness.Worker.Tick(ct);

        if (!streaming)
        {
            Assert.Empty(tunnel.Chunks(id));
            var result = tunnel.Result(id);
            Assert.NotNull(result);
            Assert.True(result!.Ok);
            Assert.Null(result.Error);
            switch (capability)
            {
                case RemoteSynapseCapabilities.Chat:
                    var chat = tunnel.ResultPayload(id, DeviceWireJson.Default.DeviceChunk)!;
                    Assert.Equal("ab", chat.Delta);
                    Assert.True(chat.Done);
                    Assert.Equal(7, chat.OutputTokens);
                    break;
                case RemoteSynapseCapabilities.Sandbox:
                    var sandboxed = tunnel.ResultPayload(id, DeviceWireJson.Default.ConnectedSandboxResponse)!;
                    Assert.Equal("{\"fallback\":true}", sandboxed.ResultJson);
                    Assert.Equal(harness.MachineId, sandboxed.ExecutedByMachineId);
                    Assert.Equal(0, sandbox.StreamingCalls);
                    break;
                case RemoteSynapseCapabilities.Engineering:
                    var engineered = tunnel.ResultPayload(id, EngineeringWireJson.Default.ConnectedEngineeringResponse)!;
                    Assert.True(engineered.Ok);
                    Assert.Equal("run-" + id, engineered.RunId);
                    Assert.Equal(harness.MachineId, engineered.ExecutedByMachineId);
                    break;
                default:
                    var resource = tunnel.ResultPayload(id, DeviceWireJson.Default.PcResourceResponse)!;
                    Assert.True(resource.Ok);
                    Assert.Equal("{\"job\":\"" + id + "\"}", resource.ResultJson);
                    Assert.Equal(harness.MachineId, resource.ExecutedByMachineId);
                    break;
            }

            return;
        }

        Assert.Null(tunnel.Result(id));
        var envelope = tunnel.Chunks(id);
        Assert.True(envelope.Count >= 2);
        Assert.Equal(Enumerable.Range(0, envelope.Count).Select(static i => (long)i), envelope.Select(static c => c.Seq));
        Assert.True(envelope[^1].Done);
        Assert.All(envelope.Take(envelope.Count - 1), static c => Assert.False(c.Done));
        switch (capability)
        {
            case RemoteSynapseCapabilities.Chat:
                Assert.Equal(["a", "b", null], tunnel.ChunkPayloads(id, DeviceWireJson.Default.DeviceChunk).Select(static c => c.Delta));
                break;
            case RemoteSynapseCapabilities.Sandbox:
                var sandboxChunks = tunnel.ChunkPayloads(id, DeviceWireJson.Default.SandboxStreamChunk);
                Assert.Equal("sandbox out\n", sandboxChunks[0].Stdout);
                Assert.Equal("{\"streamed\":true}", sandboxChunks[^1].Result!.ResultJson);
                Assert.Equal(harness.MachineId, sandboxChunks[^1].Result!.ExecutedByMachineId);
                Assert.Equal(0, sandbox.UnaryExecuteCalls);
                break;
            default:
                var engineeringChunks = tunnel.ChunkPayloads(id, EngineeringWireJson.Default.EngineeringStreamChunk);
                Assert.Equal("building", engineeringChunks[0].Stage);
                Assert.True(engineeringChunks[^1].Result!.Ok);
                Assert.Equal(harness.MachineId, engineeringChunks[^1].Result!.ExecutedByMachineId);
                break;
        }
    }

    private static async Task VerifyUnservedCapabilityRefused(bool streaming)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"]);
        harness.Server.Tunnel.EnqueueSandbox(NewSandboxJob("sb-unserved"), streaming);

        await harness.Worker.Tick(ct);

        var error = streaming
            ? Assert.Single(harness.Server.Tunnel.Chunks("sb-unserved")) is { Done: true, PayloadJson: null } chunk ? chunk.Error : null
            : harness.Server.Tunnel.Result("sb-unserved") is { Ok: false, PayloadJson: null } result ? result.Error : null;
        Assert.Equal("unsupported-capability: 'sandbox' is not served by this PC.", error);
    }

    private static async Task AMalformedPayloadIsAnsweredAsAFailedCall()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await Open(ready: ["qwen2.5-coder:14b"]);
        harness.Server.Tunnel.Enqueue(new RemoteSynapseCall("bad-1", RemoteSynapseCapabilities.Chat, "null", Streaming: false));
        harness.Server.Tunnel.Enqueue(new RemoteSynapseCall("bad-2", RemoteSynapseCapabilities.Chat, "{not json", Streaming: true));

        await harness.Worker.Tick(ct);
        await harness.Worker.Tick(ct);

        var unary = harness.Server.Tunnel.Result("bad-1");
        Assert.False(unary!.Ok);
        Assert.Null(unary.PayloadJson);
        Assert.Contains("carried no request", unary.Error, StringComparison.Ordinal);
        var streamed = Assert.Single(harness.Server.Tunnel.Chunks("bad-2"));
        Assert.True(streamed.Done);
        Assert.Null(streamed.PayloadJson);
        Assert.False(string.IsNullOrWhiteSpace(streamed.Error));
    }

    [Fact]
    public async Task DeviceWorkerLongPollingBackoffRevocationAndStreamErrorIsolation()
    {
        await ALongRunningCallDoesNotHoldUpTheNextPoll();
        await ABlockedLongPollDoesNotStarveHeartbeatsAndStoppingCancelsIt();
        await PollErrorsBackOffWithBoundedJitteredExponentialDelayWhileRunningCallsFinish();
        await RevocationSeenByARunningCallCancelsTheBlockedPollAndRevokesCredentials();
        await StreamingSandboxExecutorStreamsChunksAndAMidStreamFailureEndsWithOneTerminalChunk();
        await RevocationDuringHeartbeatDelayClassifiesAsRevokedAndResetsAndPersistsStatus();
        await StreamingSandboxTransportWriteErrorIsIsolatedFromSandboxCatchBlock();
    }

    private static async Task ALongRunningCallDoesNotHoldUpTheNextPoll()
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        consent.SetAllowWindowsFolderGateway(true);
        var sandbox = new BlockingSandboxExecutor();
        var resource = new FakeLocalResourceExecutor();

        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            runtimeAnswers: ["pong"],
            localSandbox: sandbox,
            consentStore: consent,
            resourceConsent: consent,
            localResourceExecutor: resource);

        harness.Server.EnqueueSandbox(NewSandboxJob("sb-1"));
        await harness.Worker.StartAsync(ct);
        try
        {
            await sandbox.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            // While the sandbox call is still running, more chat and resource calls arrive on the same tunnel.
            harness.Server.Enqueue(NewChatJob("chat-1"));
            harness.Server.Enqueue(NewChatJob("chat-2"));
            harness.Server.EnqueueResource(NewResourceJob("res-1"));
            harness.Server.EnqueueResource(NewResourceJob("res-2"));

            await WaitUntilAsync(
                () => harness.Server.Stream("chat-1").Count > 0
                    && harness.Server.Stream("chat-2").Count > 0
                    && harness.Server.ResourceResult("res-1") is { Ok: true }
                    && harness.Server.ResourceResult("res-2") is { Ok: true },
                TimeSpan.FromSeconds(5),
                ct);

            Assert.Null(harness.Server.SandboxResult("sb-1"));
            Assert.Equal(["pong", null], harness.Server.Stream("chat-1").Select(static c => c.Delta));
            Assert.Equal(["pong", null], harness.Server.Stream("chat-2").Select(static c => c.Delta));
            Assert.Equal(harness.MachineId, harness.Server.ResourceResult("res-1")!.ExecutedByMachineId);
            Assert.Equal(harness.MachineId, harness.Server.ResourceResult("res-2")!.ExecutedByMachineId);

            sandbox.Release.TrySetResult();
            await WaitUntilAsync(
                () => harness.Server.SandboxResult("sb-1") is { Handled: true },
                TimeSpan.FromSeconds(5),
                ct);

            Assert.Equal(harness.MachineId, harness.Server.SandboxResult("sb-1")!.ExecutedByMachineId);
        }
        finally
        {
            await harness.Worker.StopAsync(ct);
        }
    }

    private static async Task ABlockedLongPollDoesNotStarveHeartbeatsAndStoppingCancelsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new StaticOptionsMonitor<DevicesOptions>(new DevicesOptions
        {
            Compute = new ComputeCapabilityOptions
            {
                ConsentMode = ComputeConsentMode.ExplicitToggle,
                AllowClientCodeSandbox = true,
                HeartbeatIntervalSeconds = 15,
            },
        });

        await using var harness = await Open(ready: ["qwen2.5-coder:14b"], options: options);

        var pollStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pollCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Server.Tunnel.PollOverride = async token =>
        {
            pollStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                pollCancelled.TrySetResult();
                throw;
            }
        };

        await harness.Worker.StartAsync(ct);
        try
        {
            await pollStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Equal(1, harness.Server.CapabilityReportsCount);

            // Advance FakeTimeProvider by the heartbeat interval while the tunnel is STILL blocked on long-poll.
            await harness.Clock.WaitForTimerAsync(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5), ct);
            harness.Clock.Advance(TimeSpan.FromSeconds(15));
            await WaitUntilAsync(
                () => harness.Server.CapabilityReportsCount >= 2,
                TimeSpan.FromSeconds(5),
                ct);

            Assert.False(pollCancelled.Task.IsCompleted);
        }
        finally
        {
            await harness.Worker.StopAsync(ct);
        }

        await pollCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    private static async Task PollErrorsBackOffWithBoundedJitteredExponentialDelayWhileRunningCallsFinish()
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        var sandbox = new BlockingSandboxExecutor();

        // Deterministic jitter=0.5 => jitter factor = 0.75 + 0.5*0.5 = 1.0 (exact 500ms, 1000ms, 2000ms).
        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            localSandbox: sandbox,
            consentStore: consent,
            jitterProvider: static () => 0.5);

        var attempts = 0;
        var thirdFailureObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Server.Tunnel.PollOverride = async token =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            if (attempt == 1)
            {
                return FakeTunnelRelay.Call("sb-running", RemoteSynapseCapabilities.Sandbox, NewSandboxJob("sb-running"), DeviceWireJson.Default.ConnectedSandboxRequest, streaming: false);
            }

            if (attempt <= 4)
            {
                if (attempt == 4)
                {
                    thirdFailureObserved.TrySetResult();
                }

                throw new HttpRequestException($"Simulated relay 500 (attempt {attempt}).");
            }

            if (attempt == 5)
            {
                return FakeTunnelRelay.Call("sb-recovered", RemoteSynapseCapabilities.Sandbox, NewSandboxJob("sb-recovered"), DeviceWireJson.Default.ConnectedSandboxRequest, streaming: false);
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        };

        await harness.Worker.StartAsync(ct);
        try
        {
            // The first failure registers its 500ms backoff timer while the first call is still running.
            await harness.Clock.WaitForTimerAsync(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5), ct);
            await sandbox.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Equal(2, Volatile.Read(ref attempts));

            // A poll failure does not touch the call already running.
            sandbox.Release.TrySetResult();
            await WaitUntilAsync(() => harness.Server.SandboxResult("sb-running") is { Handled: true }, TimeSpan.FromSeconds(5), ct);

            // Advance 500ms -> attempt 3 fails and registers its 1000ms backoff timer.
            harness.Clock.Advance(TimeSpan.FromMilliseconds(500));
            await harness.Clock.WaitForTimerAsync(TimeSpan.FromMilliseconds(1000), TimeSpan.FromSeconds(5), ct);
            Assert.Equal(3, Volatile.Read(ref attempts));

            // Advance 900ms (not yet 1000ms) -> still waiting.
            harness.Clock.Advance(TimeSpan.FromMilliseconds(900));
            await Task.Delay(25, ct);
            Assert.Equal(3, Volatile.Read(ref attempts));

            // Advance remaining 100ms -> attempt 4 fails and registers its 2000ms backoff timer.
            harness.Clock.Advance(TimeSpan.FromMilliseconds(100));
            await thirdFailureObserved.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await harness.Clock.WaitForTimerAsync(TimeSpan.FromMilliseconds(2000), TimeSpan.FromSeconds(5), ct);

            // Advance 2000ms -> attempt 5 succeeds and executes the next call.
            harness.Clock.Advance(TimeSpan.FromMilliseconds(2000));
            await WaitUntilAsync(
                () => harness.Server.SandboxResult("sb-recovered") is { Handled: true },
                TimeSpan.FromSeconds(5),
                ct);
            Assert.Contains(harness.Logs, static line => line.Contains("tunnel poll could not reach cloud (attempt 3)", StringComparison.Ordinal));
        }
        finally
        {
            await harness.Worker.StopAsync(ct);
        }

        // Verify ComputeBackoffDelay bounds and capping directly.
        Assert.Equal(TimeSpan.FromMilliseconds(375), DeviceWorker.ComputeBackoffDelay(1, static () => 0.0));
        Assert.Equal(TimeSpan.FromMilliseconds(500), DeviceWorker.ComputeBackoffDelay(1, static () => 0.5));
        Assert.Equal(TimeSpan.FromMilliseconds(625), DeviceWorker.ComputeBackoffDelay(1, static () => 1.0));
        Assert.Equal(TimeSpan.FromMilliseconds(1000), DeviceWorker.ComputeBackoffDelay(2, static () => 0.5));
        Assert.Equal(TimeSpan.FromMilliseconds(2000), DeviceWorker.ComputeBackoffDelay(3, static () => 0.5));
        Assert.Equal(DeviceWorker.MaxBackoffDelay, DeviceWorker.ComputeBackoffDelay(10, static () => 1.0));
        Assert.True(DeviceWorker.ComputeBackoffDelay(10, static () => 0.0) <= DeviceWorker.MaxBackoffDelay);
    }

    private static async Task RevocationSeenByARunningCallCancelsTheBlockedPollAndRevokesCredentials()
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        var sandbox = new BlockingSandboxExecutor();

        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            localSandbox: sandbox,
            consentStore: consent);

        var pollBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pollCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var polls = 0;
        harness.Server.Tunnel.PollOverride = async token =>
        {
            if (Interlocked.Increment(ref polls) == 1)
            {
                return FakeTunnelRelay.Call("sb-revoked", RemoteSynapseCapabilities.Sandbox, NewSandboxJob("sb-revoked"), DeviceWireJson.Default.ConnectedSandboxRequest, streaming: false);
            }

            pollBlocked.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                pollCancelled.TrySetResult();
                throw;
            }
        };

        await harness.Worker.StartAsync(ct);
        try
        {
            await Task.WhenAll(
                sandbox.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct),
                pollBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));

            // The relay now rejects the credential; the running call meets it when it posts its result.
            harness.Server.RejectWith401 = true;
            sandbox.Release.TrySetResult();

            await pollCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            await WaitUntilAsync(() => harness.Credentials.IsRevoked, TimeSpan.FromSeconds(5), ct);
            Assert.False(File.Exists(harness.Credentials.FilePath));
            Assert.Null(harness.Server.SandboxResult("sb-revoked"));
        }
        finally
        {
            await harness.Worker.StopAsync(ct);
        }
    }

    private static async Task StreamingSandboxExecutorStreamsChunksAndAMidStreamFailureEndsWithOneTerminalChunk()
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        var streamingExecutor = new FakeStreamingSandboxExecutor(
            chunks:
            [
                new SandboxStreamChunk(Progress: "compiling"),
                new SandboxStreamChunk(Stdout: "hello stdout\n"),
                new SandboxStreamChunk(Stderr: "warn stderr\n"),
                new SandboxStreamChunk(
                    Done: true,
                    Result: new ConnectedSandboxResponse(
                        Handled: true,
                        ResultJson: "{\"ok\":true}",
                        UpdatedStateJson: null,
                        Error: null)),
            ]);

        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            localSandbox: streamingExecutor,
            consentStore: consent);

        // 1. A streaming call streams every chunk and stamps ExecutedByMachineId.
        harness.Server.EnqueueSandbox(NewSandboxJob("sb-stream-ok"), streaming: true);
        await harness.Worker.Tick(ct);

        var streamed = harness.Server.SandboxStream("sb-stream-ok");
        Assert.Equal(4, streamed.Count);
        Assert.Equal("compiling", streamed[0].Progress);
        Assert.Equal("hello stdout\n", streamed[1].Stdout);
        Assert.Equal("warn stderr\n", streamed[2].Stderr);
        Assert.True(streamed[3].Done);
        Assert.NotNull(streamed[3].Result);
        Assert.True(streamed[3].Result!.Handled);
        Assert.Equal("{\"ok\":true}", streamed[3].Result!.ResultJson);
        Assert.Equal(harness.MachineId, streamed[3].Result!.ExecutedByMachineId);
        Assert.Null(harness.Server.SandboxResult("sb-stream-ok"));

        // 2. Mid-stream exception still emits one terminal Done=true error chunk on the stream.
        streamingExecutor.ThrowAfterFirstChunk = new InvalidOperationException("sandbox crashed");
        harness.Server.EnqueueSandbox(NewSandboxJob("sb-stream-err"), streaming: true);
        await harness.Worker.Tick(ct);

        var errStream = harness.Server.SandboxStream("sb-stream-err");
        Assert.Equal(2, errStream.Count);
        Assert.Equal("compiling", errStream[0].Progress);
        Assert.True(errStream[1].Done);
        Assert.Equal("sandbox crashed", errStream[1].Error);
        Assert.NotNull(errStream[1].Result);
        Assert.False(errStream[1].Result!.Handled);
        Assert.Equal(harness.MachineId, errStream[1].Result!.ExecutedByMachineId);
        Assert.True(harness.Server.Tunnel.Chunks("sb-stream-err")[^1].Done);
        Assert.Equal(2, streamingExecutor.StreamingCalls);
        Assert.Equal(0, streamingExecutor.UnaryExecuteCalls);
    }

    private static async Task RevocationDuringHeartbeatDelayClassifiesAsRevokedAndResetsAndPersistsStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        var sandbox = new FakeLocalSandboxExecutor();
        var services = new RecordingServiceProvider();
        var options = new StaticOptionsMonitor<DevicesOptions>(new DevicesOptions
        {
            Compute = new ComputeCapabilityOptions
            {
                ConsentMode = ComputeConsentMode.ExplicitToggle,
                AllowClientCodeSandbox = true,
                HeartbeatIntervalSeconds = 60,
            },
        });

        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            options: options,
            services: services,
            localSandbox: sandbox,
            consentStore: consent);

        var pollBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var triggerRevoke = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Server.Tunnel.PollOverride = async token =>
        {
            pollBlocked.TrySetResult();
            await triggerRevoke.Task.WaitAsync(token);
            return null;
        };

        await harness.Worker.StartAsync(ct);
        try
        {
            // Ensure heartbeat loop is actively parked in DelayOrWakeQuietlyAsync (60s timer)
            // and the tunnel poll is active before triggering 401 SignalRevoked.
            await Task.WhenAll(
                harness.Clock.WaitForTimerAsync(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(5), ct),
                pollBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));

            Assert.Equal(1, harness.Server.ModelsReportsCount);
            Assert.Equal(1, harness.Server.CapabilityReportsCount);

            harness.Server.RejectWith401 = true;
            triggerRevoke.TrySetResult();

            // Revocation must complete cleanly without faulting Task.WhenAll and invoke PersistRevokedStatusBestEffortAsync.
            await WaitUntilAsync(
                () => harness.Credentials.IsRevoked && services.EdgeAuthorityLookups >= 1,
                TimeSpan.FromSeconds(5),
                ct);

            // Wait for ExecuteAsync's post-revocation ErrorDelay timer to be registered.
            await harness.Clock.WaitForTimerAsync(DeviceWorker.ErrorDelay, TimeSpan.FromSeconds(5), ct);

            // Must NOT be misclassified as a cloud timeout.
            Assert.DoesNotContain(harness.Logs, static line => line.Contains("cloud call timed out", StringComparison.OrdinalIgnoreCase));

            // Verify ResetAdvertisedAsync executed: re-write credentials WITHOUT calling NotifyLinkChanged()
            // and advance only ErrorDelay (5s << 60s HeartbeatIntervalSeconds). Models and capabilities
            // are only re-reported immediately if ResetAdvertisedAsync cleared _reportedOnce and _computeReportedOnce.
            harness.Server.Tunnel.PollOverride = null;
            harness.Server.RejectWith401 = false;
            using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                await harness.Credentials.Write(new LinkSecrets(
                    new Uri("https://cloud.test"),
                    "cred2",
                    "cred2.access-1",
                    harness.Clock.GetUtcNow().AddMinutes(15),
                    "cred2.refresh-1",
                    harness.Clock.GetUtcNow().AddDays(30),
                    key.ExportPkcs8PrivateKey()), ct);
            }

            harness.Clock.Advance(DeviceWorker.ErrorDelay);

            await WaitUntilAsync(
                () => harness.Server.ModelsReportsCount >= 2 && harness.Server.CapabilityReportsCount >= 2,
                TimeSpan.FromSeconds(5),
                ct);
        }
        finally
        {
            await harness.Worker.StopAsync(ct);
        }
    }

    private static async Task StreamingSandboxTransportWriteErrorIsIsolatedFromSandboxCatchBlock()
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        var streamingExecutor = new FakeStreamingSandboxExecutor(
            chunks:
            [
                new SandboxStreamChunk(Progress: "compiling"),
                new SandboxStreamChunk(Stdout: "hello stdout\n"),
                new SandboxStreamChunk(
                    Done: true,
                    Result: new ConnectedSandboxResponse(
                        Handled: true,
                        ResultJson: "{\"ok\":true}",
                        UpdatedStateJson: null,
                        Error: null)),
            ]);

        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            localSandbox: streamingExecutor,
            consentStore: consent);

        var failingStream = new FailingWriteStream(new IOException("Simulated transport write failure"));
        harness.Server.Tunnel.StreamOverride = async (request, token) =>
        {
            await request.Content!.CopyToAsync(failingStream, token);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        };

        harness.Server.EnqueueSandbox(NewSandboxJob("sb-write-err"), streaming: true);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Worker.Tick(ct));
        var inner = Assert.IsType<IOException>(ex.InnerException);
        Assert.Contains("Simulated transport write failure", inner.Message, StringComparison.Ordinal);

        // Neither the handler nor the pump caught the transport error or emitted a synthetic terminal chunk.
        Assert.DoesNotContain(harness.Logs, static line => line.Contains("failed with", StringComparison.Ordinal));
        Assert.DoesNotContain(failingStream.ObservedPayloads, static payload => payload.Contains("\"done\":true", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, streamingExecutor.StreamingCalls);
        Assert.Equal(1, streamingExecutor.StreamingChunksYielded);
        Assert.Equal(0, streamingExecutor.UnaryExecuteCalls);
        Assert.Null(harness.Server.SandboxResult("sb-write-err"));
    }

    private static async Task ACallTheRelayNoLongerHoldsIsDroppedWithoutReExecution()
    {
        await VerifyExpiredCallDropped(false);
        await VerifyExpiredCallDropped(true);
    }

    private static async Task VerifyExpiredCallDropped(bool streaming)
    {
        var ct = TestContext.Current.CancellationToken;
        var consent = new ClientCodeSandboxConsentStore(initialAllow: true);
        var executor = new FakeStreamingSandboxExecutor(
            chunks:
            [
                new SandboxStreamChunk(Progress: "side-effect-ran"),
                new SandboxStreamChunk(Done: true, Result: new ConnectedSandboxResponse(true, "{\"streamed\":true}", null, null)),
            ]);

        await using var harness = await Open(
            ready: ["qwen2.5-coder:14b"],
            localSandbox: executor,
            consentStore: consent);
        var answers = 0;
        harness.Server.AnswerOverride = async (request, token) =>
        {
            Interlocked.Increment(ref answers);
            _ = await request.Content!.ReadAsStringAsync(token);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };

        harness.Server.EnqueueSandbox(NewSandboxJob("sb-expired"), streaming);
        await harness.Worker.Tick(ct);

        // The relay answered 404 (expired or not owned): one execution, one answer, no retry and no fallback run.
        Assert.Equal(1, Volatile.Read(ref answers));
        Assert.Equal(streaming ? 1 : 0, executor.StreamingCalls);
        Assert.Equal(streaming ? 0 : 1, executor.UnaryExecuteCalls);
        Assert.Contains(harness.Logs, static line => line.Contains("Relay no longer holds tunnel call sb-expired", StringComparison.Ordinal));
    }

    private static ConnectedEngineeringRequest NewEngineeringJob(string jobId) => new(
        JobId: jobId,
        BrainId: "owner",
        RunId: "run-" + jobId,
        RepoSlug: "intochat/intochat",
        Goal: "fix",
        TimeoutSeconds: 60);

    private static DeviceChatJob NewChatJob(string jobId) => new(
        jobId,
        "qwen2.5-coder:14b",
        [new DeviceMessage("user", "ping")],
        Temperature: null,
        MaxOutputTokens: 32,
        TraceParent: null);

    private static ConnectedSandboxRequest NewSandboxJob(string jobId) => new(
        JobId: jobId,
        BrainId: "owner",
        AppKey: "test-app",
        Version: "1.0.0",
        Digest: "sha256:test",
        AssemblyBase64: string.Empty,
        Command: "run",
        PayloadJson: "{}",
        StateJson: null,
        SettingsJson: null,
        KernelCallbackUrl: null,
        AppToken: "tok",
        AllowedContracts: []);

    private static PcResourceRequest NewResourceJob(string jobId) => new(
        JobId: jobId,
        BrainId: "owner",
        Capability: ClientComputeConsentPolicy.WindowsFolderGatewayCapability,
        Operation: "list",
        PayloadJson: "{}");

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException($"Condition was not satisfied within {timeout.TotalSeconds:F1}s.");
            }

            await Task.Delay(15, ct);
        }
    }

    private static async Task<Harness> Open(
        string[] ready,
        string[]? runtimeAnswers = null,
        bool joined = true,
        IOptionsMonitor<DevicesOptions>? options = null,
        IServiceProvider? services = null,
        ILocalSandboxExecutor? localSandbox = null,
        IClientCodeSandboxConsent? consentStore = null,
        IClientResourceConsent? resourceConsent = null,
        ILocalPcResourceExecutor? localResourceExecutor = null,
        Func<double>? jitterProvider = null,
        IClientEngineeringConsent? engineeringConsent = null,
        ILocalEngineeringExecutor? localEngineeringExecutor = null)
    {
        var tempRoot = new DigitalBrain.Testing.TempDirectory("intochat-device-worker-facts-");
        var root = tempRoot.Path;
        var clock = new TrackingFakeTimeProvider(new DateTimeOffset(2026, 11, 21, 12, 0, 0, TimeSpan.Zero));
        var machine = new MachineId(Path.Combine(root, "machine-id"));
        var credentials = new DeviceCredentials(new XorProtector(), Path.Combine(root, "devices", "link.bin"));
        if (joined)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            await credentials.Write(new LinkSecrets(
                new Uri("https://cloud.test"),
                "cred1",
                "cred1.access-1",
                clock.GetUtcNow().AddMinutes(15),
                "cred1.refresh-1",
                clock.GetUtcNow().AddDays(30),
                key.ExportPkcs8PrivateKey()));
        }

        var server = new FakeRelayServer();
        var http = new HttpClient(server);
        var cloud = new CloudClient(http, credentials, clock);
        var runtime = new FakeLocalRuntime(ready, runtimeAnswers ?? ["ok"]);
        var logs = new List<string>();
        var logger = new ListLogger<DeviceWorker>(logs);
        var worker = new DeviceWorker(
            cloud,
            credentials,
            [runtime],
            machine,
            logger,
            clock,
            () => "vlad-pc",
            services: services,
            options: options,
            computeRouter: null,
            localSandbox: localSandbox,
            consentStore: consentStore,
            resourceConsent: resourceConsent,
            localResourceExecutor: localResourceExecutor,
            jitterProvider: jitterProvider,
            engineeringConsent: engineeringConsent,
            localEngineeringExecutor: localEngineeringExecutor);

        return new Harness(worker, server, runtime, logs, http, tempRoot, clock, credentials, machine.Value);
    }

    private sealed class Harness(
        DeviceWorker worker,
        FakeRelayServer server,
        FakeLocalRuntime runtime,
        List<string> logs,
        HttpClient http,
        DigitalBrain.Testing.TempDirectory tempRoot,
        TrackingFakeTimeProvider clock,
        DeviceCredentials credentials,
        string machineId) : IAsyncDisposable
    {
        public DeviceWorker Worker => worker;
        public FakeRelayServer Server => server;
        public FakeLocalRuntime Runtime => runtime;
        public IReadOnlyList<string> Logs => logs;
        public TrackingFakeTimeProvider Clock => clock;
        public DeviceCredentials Credentials => credentials;
        public string MachineId => machineId;

        public ValueTask DisposeAsync()
        {
            try
            {
                worker.Dispose();
                http.Dispose();
            }
            finally
            {
                tempRoot.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class XorProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] key) => [.. key.Select(static b => (byte)(b ^ 0x33))];
        public byte[] Unprotect(byte[] stored) => [.. stored.Select(static b => (byte)(b ^ 0x33))];
    }

    private sealed class TrackingFakeTimeProvider(DateTimeOffset startDateTime) : FakeTimeProvider(startDateTime)
    {
        private readonly ConcurrentQueue<TimeSpan> _registeredDueTimes = new();
        private readonly SemaphoreSlim _timerCreated = new(0);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _registeredDueTimes.Enqueue(dueTime);
            _timerCreated.Release();
            return timer;
        }

        public async Task WaitForTimerAsync(TimeSpan expectedDueTime, TimeSpan timeout, CancellationToken ct)
        {
            var deadline = DateTimeOffset.UtcNow + timeout;
            while (true)
            {
                while (_registeredDueTimes.TryDequeue(out var due))
                {
                    if (due == expectedDueTime)
                    {
                        return;
                    }
                }

                var remaining = deadline - DateTimeOffset.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException($"Timer with dueTime {expectedDueTime} was not registered within {timeout.TotalSeconds:F1}s.");
                }

                await _timerCreated.WaitAsync(remaining, ct);
            }
        }
    }

    private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;
        public T Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeLocalSandboxExecutor : ILocalSandboxExecutor
    {
        public Task<ConnectedSandboxResponse> ExecuteAsync(ConnectedSandboxRequest request, CancellationToken ct = default)
            => Task.FromResult(new ConnectedSandboxResponse(
                Handled: true,
                ResultJson: "{\"job\":\"" + request.JobId + "\"}",
                UpdatedStateJson: null,
                Error: null));
    }

    private sealed class FakeStreamingSandboxExecutor(SandboxStreamChunk[] chunks) : IStreamingLocalSandboxExecutor
    {
        private int _streamingCalls;
        private int _streamingChunksYielded;
        private int _unaryExecuteCalls;

        public Exception? ThrowAfterFirstChunk { get; set; }
        public int StreamingCalls => Volatile.Read(ref _streamingCalls);
        public int StreamingChunksYielded => Volatile.Read(ref _streamingChunksYielded);
        public int UnaryExecuteCalls => Volatile.Read(ref _unaryExecuteCalls);

        public Task<ConnectedSandboxResponse> ExecuteAsync(ConnectedSandboxRequest request, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _unaryExecuteCalls);
            return Task.FromResult(new ConnectedSandboxResponse(
                Handled: true,
                ResultJson: "{\"fallback\":true}",
                UpdatedStateJson: null,
                Error: null));
        }

        public async IAsyncEnumerable<SandboxStreamChunk> ExecuteStreamingAsync(
            ConnectedSandboxRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            Interlocked.Increment(ref _streamingCalls);
            for (var i = 0; i < chunks.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Yield();
                Interlocked.Increment(ref _streamingChunksYielded);
                yield return chunks[i];
                if (i == 0 && ThrowAfterFirstChunk is not null)
                {
                    throw ThrowAfterFirstChunk;
                }
            }
        }
    }

    private sealed class RecordingServiceProvider : IServiceProvider
    {
        private int _edgeAuthorityLookups;

        public int EdgeAuthorityLookups => Volatile.Read(ref _edgeAuthorityLookups);

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(EdgeAuthority))
            {
                Interlocked.Increment(ref _edgeAuthorityLookups);
            }

            return null;
        }
    }

    private sealed class FailingWriteStream(Exception error) : Stream
    {
        private readonly List<string> _observedPayloads = [];

        public IReadOnlyList<string> ObservedPayloads => _observedPayloads;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }

        public override void Flush() => throw error;
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.FromException(error);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            _observedPayloads.Add(Encoding.UTF8.GetString(buffer, offset, count));
            throw error;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _observedPayloads.Add(Encoding.UTF8.GetString(buffer.Span));
            return ValueTask.FromException(error);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            _observedPayloads.Add(Encoding.UTF8.GetString(buffer, offset, count));
            return Task.FromException(error);
        }
    }

    private sealed class FakeLocalResourceExecutor : ILocalPcResourceExecutor
    {
        public Task<string[]> GetConsentedFolderLabelsAsync(CancellationToken ct = default)
            => Task.FromResult<string[]>(["Projects"]);

        public Task<PcResourceResponse> ExecuteAsync(PcResourceRequest request, CancellationToken ct = default)
            => Task.FromResult(new PcResourceResponse(Ok: true, ResultJson: "{\"job\":\"" + request.JobId + "\"}"));
    }

    private sealed class BlockingSandboxExecutor : ILocalSandboxExecutor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ConnectedSandboxResponse> ExecuteAsync(ConnectedSandboxRequest request, CancellationToken ct = default)
        {
            Started.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return new ConnectedSandboxResponse(Handled: true, ResultJson: "{\"job\":\"" + request.JobId + "\"}", UpdatedStateJson: null, Error: null);
        }
    }

    private sealed class FakeStreamingEngineeringExecutor : IStreamingLocalEngineeringExecutor
    {
        public Task<ConnectedEngineeringResponse> ExecuteAsync(ConnectedEngineeringRequest request, CancellationToken ct = default)
            => Task.FromResult(new ConnectedEngineeringResponse(Ok: true, RunId: request.RunId, SummaryText: "unary"));

        public async IAsyncEnumerable<EngineeringStreamChunk> ExecuteStreamingAsync(
            ConnectedEngineeringRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            yield return new EngineeringStreamChunk(Stage: "building");
            yield return new EngineeringStreamChunk(Done: true, Result: new ConnectedEngineeringResponse(Ok: true, RunId: request.RunId, SummaryText: "streamed"));
        }
    }

    private sealed class FakeRelayServer : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _requestPaths = new();
        private int _modelsReportsCount;
        private int _capabilityReportsCount;

        public FakeTunnelRelay Tunnel { get; } = new();
        public IReadOnlyCollection<string> RequestPaths => _requestPaths;
        public ModelsReport? LastReport { get; private set; }
        public int ModelsReportsCount => Volatile.Read(ref _modelsReportsCount);
        public int CapabilityReportsCount => Volatile.Read(ref _capabilityReportsCount);
        public volatile bool RejectWith401;

        // Replaces every answer the PC posts (result or stream).
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? AnswerOverride { get; set; }

        public void Enqueue(DeviceChatJob job) => Tunnel.EnqueueChat(job);
        public void EnqueueSandbox(ConnectedSandboxRequest job, bool streaming = false) => Tunnel.EnqueueSandbox(job, streaming);
        public void EnqueueResource(PcResourceRequest job) => Tunnel.EnqueueResource(job);

        public IReadOnlyList<DeviceChunk> Stream(string jobId) => Tunnel.ChunkPayloads(jobId, DeviceWireJson.Default.DeviceChunk);

        public IReadOnlyList<SandboxStreamChunk> SandboxStream(string jobId) => Tunnel.ChunkPayloads(jobId, DeviceWireJson.Default.SandboxStreamChunk);

        public ConnectedSandboxResponse? SandboxResult(string jobId) => Tunnel.ResultPayload(jobId, DeviceWireJson.Default.ConnectedSandboxResponse);

        public PcResourceResponse? ResourceResult(string jobId) => Tunnel.ResultPayload(jobId, DeviceWireJson.Default.PcResourceResponse);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            _requestPaths.Enqueue(path);

            if (RejectWith401)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (path == DeviceRoutes.Models && request.Method == HttpMethod.Put)
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                LastReport = JsonSerializer.Deserialize(body, DeviceWireJson.Default.ModelsReport);
                Interlocked.Increment(ref _modelsReportsCount);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path == DeviceRoutes.ComputeCapability && request.Method == HttpMethod.Put)
            {
                _ = await request.Content!.ReadAsStringAsync(cancellationToken);
                Interlocked.Increment(ref _capabilityReportsCount);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (AnswerOverride is not null
                && request.Method == HttpMethod.Post
                && path.StartsWith(CircleRoutes.Prefix + "/tunnel/", StringComparison.Ordinal))
            {
                return await AnswerOverride(request, cancellationToken);
            }

            return await Tunnel.TryHandle(request, cancellationToken) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private sealed class FakeLocalRuntime : ILocalRuntime
    {
        private readonly List<ModelCard> _installed = [];
        private readonly string[] _answers;
        private int _chatCalls;

        public FakeLocalRuntime(string[] ready, string[] answers)
        {
            _answers = answers;
            foreach (var id in ready)
            {
                AddInstalled(id);
            }
        }

        public RuntimeId Id => RuntimeId.Ollama;
        public int ChatCalls => Volatile.Read(ref _chatCalls);
        public string? LastTraceId { get; private set; }

        public void AddInstalled(string id)
            => _installed.Add(new ModelCard(new ModelId(id), AiProvider.Ollama, id.Split(':')[0], id, Where.Device, Abilities.Text, Tier.Balanced));

        public Task<RuntimeStatus> Probe(CancellationToken ct)
            => Task.FromResult(new RuntimeStatus(Id, Reachable: true, Version: "0.9.0", Endpoint: new Uri("http://127.0.0.1:11434")));

        public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            foreach (var card in _installed) { yield return card; }
        }

        public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            foreach (var card in _installed) { yield return card; }
        }

        public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task Remove(ModelId id, CancellationToken ct) => Task.CompletedTask;

        public IChatClient Chat(ModelId id)
        {
            Interlocked.Increment(ref _chatCalls);
            return new FakeChatClient(_answers, traceId => LastTraceId = traceId);
        }

        private sealed class FakeChatClient(string[] deltas, Action<string?> onTrace) : IChatClient
        {
            public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
                IEnumerable<ChatMessage> messages,
                ChatOptions? options = null,
                [EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                onTrace(Activity.Current?.TraceId.ToString());
                await Task.Yield();
                foreach (var delta in deltas)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, delta);
                }
                yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 4, OutputTokenCount = 7 })]);
            }

            public object? GetService(Type serviceType, object? serviceKey = null) => null;
            public void Dispose() { }
        }
    }

    private sealed class ListLogger<T>(List<string> logs) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (logs) { logs.Add(formatter(state, exception)); }
        }
    }
}
