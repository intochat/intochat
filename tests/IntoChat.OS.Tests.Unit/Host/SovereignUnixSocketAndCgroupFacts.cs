#pragma warning disable MEAI001
using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Host;

public sealed class SovereignUnixSocketAndCgroupFacts
{
    [Fact]
    public async Task UnixSocketEndpointPreparerUnlinksStaleSocketRefusesLiveListenerAndReadinessProbeAttachesFast()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-uds-unit-");
        try
        {
            var socketPath = Path.Combine(tempDir.FullName, "run", "neurons.sock");

            // 1. Stale file at socketPath (not listening) is safely unlinked.
            Directory.CreateDirectory(Path.GetDirectoryName(socketPath)!);
            await File.WriteAllTextAsync(socketPath, "stale", ct);
            var prepared = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(socketPath);
            Assert.Equal(Path.GetFullPath(socketPath), prepared);
            Assert.False(File.Exists(prepared));

            // 2. Bind an active Unix Domain Socket listener; probe detects readiness immediately and
            // PrepareDirectoryAndCleanStaleSocket refuses to steal the live listener's socket!
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(prepared));
            listener.Listen(8);

            var acceptLoop = Task.Run(async () =>
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        using var accepted = await listener.AcceptAsync(ct);
                    }
                }
                catch (OperationCanceledException) { }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            }, ct);

            var ready = await UnixSocketReadinessProbe.WaitUntilListeningAsync(prepared, TimeSpan.FromSeconds(2), ct);
            Assert.True(ready);
            Assert.True(UnixSocketReadinessProbe.IsListening(prepared));

            var ex = Assert.Throws<IOException>(() => UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(prepared));
            Assert.Contains("already owned by a live listening process", ex.Message, StringComparison.Ordinal);

            listener.Close();
            await acceptLoop;
        }
        finally
        {
            TryDeleteTempDir(tempDir.FullName);
        }
    }

    [Fact]
    public void UnixSocketUriRoundTripsCrossPlatformPaths()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-uds-uri-");
        try
        {
            var path = Path.Combine(tempDir.FullName, "worker.sock");
            var uri = UnixSocketReadinessProbe.ToUnixUri(path);
            Assert.StartsWith("unix://", uri, StringComparison.Ordinal);
            Assert.True(UnixSocketReadinessProbe.TryExtractSocketPath(uri, out var extracted));
            Assert.Equal(Path.GetFullPath(path), extracted);
        }
        finally
        {
            TryDeleteTempDir(tempDir.FullName);
        }
    }

    [Fact]
    public void LinuxCgroupV2ConfinerEnforcesZeroSwapMemoryMaxPidsMaxAndAttachesFakeHierarchy()
    {
        var tempCgroupRoot = Directory.CreateTempSubdirectory("intochat-cgroup-v2-");
        try
        {
            File.WriteAllText(Path.Combine(tempCgroupRoot.FullName, "cgroup.controllers"), "cpu memory pids io\n");
            File.WriteAllText(Path.Combine(tempCgroupRoot.FullName, "cgroup.subtree_control"), "");

            var spec = new ConfinementSpec(
                SandboxId: "sandbox-oom-guard",
                ExecutablePath: "/usr/bin/dotnet",
                Arguments: ["IntoChat.OS.Sandbox.dll"],
                WorkingDirectory: tempCgroupRoot.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [],
                CleanEnvironment: new Dictionary<string, string>(),
                Network: NetworkPolicy.None,
                MaxMemoryBytes: 1024L * 1024 * 1024,
                MaxProcesses: 24);

            var limits = LinuxCgroupV2Confiner.FromSpec(spec);
            Assert.Equal(1024L * 1024 * 1024, limits.MaxMemoryBytes);
            Assert.Equal(0, limits.MaxSwapBytes);
            Assert.Equal(24, limits.MaxPids);

            var rendered = LinuxCgroupV2Confiner.RenderControllerValues(limits);
            Assert.Equal("1073741824", rendered["memory.max"]);
            Assert.Equal("0", rendered["memory.swap.max"]);
            Assert.Equal("24", rendered["pids.max"]);
            Assert.Equal("100", rendered["cpu.weight"]);

            // Pre-populate leaf controller files to simulate kernel cgroupfs pseudo-files, then verify TryAttachProcess
            // writes controller limits, attaches PID, and removes the cgroup leaf on Dispose.
            var sliceDir = Path.Combine(tempCgroupRoot.FullName, LinuxCgroupV2Confiner.SliceName);
            var leafDir = Path.Combine(sliceDir, "sandbox-oom-guard");
            Directory.CreateDirectory(leafDir);
            File.WriteAllText(Path.Combine(sliceDir, "cgroup.controllers"), "cpu memory pids\n");
            File.WriteAllText(Path.Combine(sliceDir, "cgroup.subtree_control"), "");
            foreach (var key in rendered.Keys)
            {
                File.WriteAllText(Path.Combine(leafDir, key), "max");
            }
            File.WriteAllText(Path.Combine(leafDir, "cgroup.procs"), "");

            var lease = LinuxCgroupV2Confiner.TryAttachProcess(
                processId: 4242,
                leafId: "sandbox-oom-guard",
                limits: limits,
                logger: NullLogger.Instance,
                cgroupRoot: tempCgroupRoot.FullName);

            Assert.NotNull(lease);
            Assert.Equal("1073741824", File.ReadAllText(Path.Combine(leafDir, "memory.max")));
            Assert.Equal("0", File.ReadAllText(Path.Combine(leafDir, "memory.swap.max")));
            Assert.Equal("24", File.ReadAllText(Path.Combine(leafDir, "pids.max")));
            Assert.Equal("100", File.ReadAllText(Path.Combine(leafDir, "cpu.weight")));
            Assert.Equal("4242", File.ReadAllText(Path.Combine(leafDir, "cgroup.procs")));

            foreach (var f in Directory.GetFiles(leafDir))
            {
                File.Delete(f);
            }

            lease!.Dispose();
            Assert.False(Directory.Exists(leafDir));
        }
        finally
        {
            TryDeleteTempDir(tempCgroupRoot.FullName);
        }
    }

    [Fact]
    public async Task SovereignTopologyLiveKitHealthCheckIsHealthyAndStartCallSelectsContainerlessDirectTalk()
    {
        var ct = TestContext.Current.CancellationToken;
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                ["LiveKit:ServerUrl"] = "ws://localhost:7880",
                ["LiveKit:ApiKey"] = LiveKitOptions.DefaultDevKey,
                ["LiveKit:ApiSecret"] = LiveKitOptions.DefaultDevSecret,
            })
            .Build();

        var healthCheck = new LiveKitHealthCheck(config, Egress.PublicOnly, TimeProvider.System);
        var health = await healthCheck.CheckHealthAsync(new HealthCheckContext(), ct);
        Assert.Equal(HealthStatus.Healthy, health.Status);

        var tickets = new TalkTicketStore(TimeProvider.System);
        var voiceClients = new StubLocalVoiceClients();
        var startHandler = new StartCallHandler(voiceClients, tickets, config);

        var caller = TestEdge.Authority.Person("owner", "owner", new BrainId("owner"));

        // 1:1 Owner <-> Ino call in Sovereign topology routes directly to /ai/talk WebSocket without LiveKit container!
        var soloPlan = await startHandler.HandleAsync(
            caller,
            conversationId: "main",
            preference: VoiceModePreference.Auto,
            includeIno: true,
            roomId: null,
            ct: ct,
            videoEnabled: false);

        Assert.Equal("websocket_talk", soloPlan.Kind);
        Assert.StartsWith("/ai/talk?conversation=main&ticket=", soloPlan.WebSocketUrl, StringComparison.Ordinal);

        // Multi-party PeerRoom call still uses LiveKit when an external room SFU is configured.
        var remoteConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                ["LiveKit:ServerUrl"] = "wss://sfu.mesh.example.test",
                ["LiveKit:ApiKey"] = "sovereign-prod-key-1234",
                ["LiveKit:ApiSecret"] = "sovereign-prod-secret-0123456789abcdef",
            })
            .Build();
        var peerHandler = new StartCallHandler(voiceClients, tickets, remoteConfig);
        var peerPlan = await peerHandler.HandleAsync(
            caller,
            conversationId: "main",
            preference: VoiceModePreference.PeerRoom,
            includeIno: true,
            roomId: "call-friends",
            ct: ct);
        Assert.Equal("peer_room", peerPlan.Kind);
        Assert.Equal("call-friends", peerPlan.RoomId);
    }

    [Fact]
    public async Task RealtimeVoiceTurnEngineBargeInTruncatesInUnder15Milliseconds()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = new FastInterruptibleSession();
        var audioOut = new CountingAudioOutput();
        var sink = new RecordingCallEventSink();
        var transcripts = new RecordingTranscriptWriter();
        var conversation = NoOpProxy.Create<IConversation>();
        var talk = new TalkVoice(new StubRealtimeClient(session), new ModelId("local-voice"), RecordsItself: true, InputRate: 24_000, Unavailable: null);
        var tools = new TalkToolDispatcher(
            static (_, _) => Task.CompletedTask,
            session,
            static (_, _, _) => Task.FromResult(string.Empty),
            NullLogger.Instance);
        var record = new CallRecord { Started = Stopwatch.GetTimestamp() };
        var floor = new ConversationFloor(TimeProvider.System);
        var epoch = floor.CurrentEpoch;
        _ = floor.TryAcceptOutboundAudio(epoch, "item-1", 24_000 * 2, 24_000, out _);

        var engine = new RealtimeVoiceTurnEngine(
            CallId.From("uds-voice"),
            "assistant",
            "Ino",
            conversation,
            talk,
            session,
            audioOut,
            sink,
            transcripts,
            tools,
            record,
            TimeProvider.System,
            NullLogger.Instance,
            floor: floor);

        // Warm JIT before measuring barge-in latency.
        await engine.InterruptAndNotifyAsync(ct);

        var epoch2 = floor.CurrentEpoch;
        _ = floor.TryAcceptOutboundAudio(epoch2, "item-2", 24_000 * 2, 24_000, out _);

        var sw = Stopwatch.StartNew();
        await engine.InterruptAndNotifyAsync(ct);
        sw.Stop();

        Assert.True(sw.Elapsed.TotalMilliseconds < 15.0, $"Expected barge-in truncation < 15ms, measured {sw.Elapsed.TotalMilliseconds:F2}ms.");
        Assert.True(audioOut.ClearedCount >= 2);
        Assert.True(session.InterruptCalls >= 2);
        Assert.Contains("listening", sink.States);
    }

    private static void TryDeleteTempDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException) { }
    }

    private class NoOpProxy : DispatchProxy
    {
        public static T Create<T>() where T : class => Create<T, NoOpProxy>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType == typeof(Task) ? Task.CompletedTask : null;
    }

    private sealed class StubLocalVoiceClients : IVoiceClients
    {
        public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<ISpeechToTextClient>(null, null, "unused"));

        public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<ITextToSpeechClient>(null, null, "unused"));

        public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
            => Task.FromResult(new TalkVoice(
                new StubRealtimeClient(new FastInterruptibleSession()),
                new ModelId("local-voice"),
                RecordsItself: true,
                InputRate: 16_000,
                Unavailable: null));
    }

    private sealed class StubRealtimeClient(IRealtimeClientSession session) : IRealtimeClient
    {
        public Task<IRealtimeClientSession> CreateSessionAsync(RealtimeSessionOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(session);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class FastInterruptibleSession : IRealtimeClientSession, IInterruptibleRealtimeSession
    {
        public int InterruptCalls { get; private set; }
        public RealtimeSessionOptions? Options => null;

        public Task InterruptAndTruncateAsync(string? itemId, int playedAudioMs, CancellationToken ct)
        {
            InterruptCalls++;
            return Task.CompletedTask;
        }

        public Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public async IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class CountingAudioOutput : ICallAudioOutput
    {
        public int ClearedCount { get; private set; }
        public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct) => Task.CompletedTask;
        public void ClearQueue() => ClearedCount++;
    }

    private sealed class RecordingCallEventSink : ICallEventSink
    {
        public List<string> States { get; } = [];
        public Task PublishStateAsync(string state, CancellationToken ct)
        {
            States.Add(state);
            return Task.CompletedTask;
        }

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct) => Task.CompletedTask;
        public Task PublishErrorAsync(string message, CancellationToken ct) => Task.CompletedTask;
        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class RecordingTranscriptWriter : ICallTranscriptWriter
    {
        public Task WriteAsync(TranscriptSegment segment, CancellationToken ct) => Task.CompletedTask;
    }
}
