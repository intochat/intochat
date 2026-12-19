using IntoChat.OS.Modules.Apps.Flows;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.Devices.Link;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Modules.Devices.Tests.Unit.Link;

// The handler base every capability shares: fail-closed refusal, failures and timeouts as the capability's own failure
// record, caller cancellation propagated, and exactly one terminal chunk per stream.
public sealed class RemoteSynapseHandlerFacts : IDisposable
{
    private readonly DigitalBrain.Testing.TempDirectory _root = new("intochat-synapse-handler-facts-");
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
    private readonly RecordingLogger _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Dispose();

    [Fact]
    public async Task AUnaryFailureIsAnsweredAsTheCapabilitysFailureRecordStampedWithThisMachine()
    {
        var handler = Sandbox(new ScriptedSandbox { Unary = _ => throw new InvalidOperationException("unit-host crashed") });

        var answer = Deserialize(await handler.CallAsync(Payload(NewSandboxJob()), Ct), DeviceWireJson.Default.ConnectedSandboxResponse);

        Assert.False(answer.Handled);
        Assert.Equal("unit-host crashed", answer.Error);
        Assert.Equal(Machine.Value, answer.ExecutedByMachineId);
        Assert.Contains(_logger.Exceptions, static error => error is InvalidOperationException);
    }

    [Fact]
    public async Task AStreamThatOmitsItsTerminalChunkGetsOneStampedTerminal()
    {
        var handler = Sandbox(new ScriptedSandbox { Chunks = [new SandboxStreamChunk(Stdout: "hello\n")] });

        var frames = await Collect(handler.StreamAsync(Payload(NewSandboxJob()), Ct));

        Assert.Equal([false, true], frames.Select(static f => f.Done));
        var chunks = frames.Select(static f => Deserialize(f.PayloadJson, DeviceWireJson.Default.SandboxStreamChunk)).ToArray();
        Assert.Equal("hello\n", chunks[0].Stdout);
        Assert.True(chunks[1].Done);
        Assert.True(chunks[1].Result!.Handled);
        Assert.Equal(Machine.Value, chunks[1].Result!.ExecutedByMachineId);
    }

    [Fact]
    public async Task AProducerExceptionEndsTheStreamWithOneTerminalErrorChunkAndLogsIt()
    {
        var handler = Sandbox(new ScriptedSandbox
        {
            Chunks = [new SandboxStreamChunk(Stdout: "partial", Done: false)],
            ThrowAfterChunks = new InvalidOperationException("boom-from-producer"),
        });

        var frames = await Collect(handler.StreamAsync(Payload(NewSandboxJob()), Ct));

        Assert.Equal(2, frames.Count);
        var terminal = Deserialize(frames[1].PayloadJson, DeviceWireJson.Default.SandboxStreamChunk);
        Assert.True(frames[1].Done);
        Assert.True(terminal.Done);
        Assert.Equal("boom-from-producer", terminal.Error);
        Assert.False(terminal.Result!.Handled);
        Assert.Equal(Machine.Value, terminal.Result.ExecutedByMachineId);
        Assert.Contains(_logger.Exceptions, static error => error is InvalidOperationException);
    }

    [Fact]
    public async Task NothingAfterTheTerminalChunkIsStreamed()
    {
        var handler = Sandbox(new ScriptedSandbox
        {
            Chunks =
            [
                new SandboxStreamChunk(Done: true, Result: new ConnectedSandboxResponse(true, "{}", null, null)),
                new SandboxStreamChunk(Stdout: "late"),
            ],
        });

        var frames = await Collect(handler.StreamAsync(Payload(NewSandboxJob()), Ct));

        Assert.True(Assert.Single(frames).Done);
    }

    [Fact]
    public async Task CallerCancellationPropagatesInsteadOfAnsweringATimeout()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var handler = Sandbox(new ScriptedSandbox { Hang = true, OnStarted = () => caller.Cancel() });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Collect(handler.StreamAsync(Payload(NewSandboxJob()), caller.Token)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.CallAsync(Payload(NewSandboxJob()), caller.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EngineeringPastItsClampedBudgetAnswersATimeoutFailure(bool streaming)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = Engineering(new HangingEngineering(started), allow: true);
        var payload = Payload(new ConnectedEngineeringRequest("eng-1", "owner", "run-1", "intochat/intochat", "fix", TimeoutSeconds: 1));

        var answer = streaming
            ? Task.Run(async () => (await Collect(handler.StreamAsync(payload, Ct)))[^1].PayloadJson, Ct)
            : Task.Run(() => handler.CallAsync(payload, Ct), Ct);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        _clock.Advance(TimeSpan.FromSeconds(15));
        var json = await answer.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        // The 1 s request is clamped to the 15 s floor.
        var expected = "Local Plane 2 engineering job exceeded 15s execution cap.";
        if (streaming)
        {
            var terminal = Deserialize(json, EngineeringWireJson.Default.EngineeringStreamChunk);
            Assert.True(terminal.Done);
            Assert.Equal(expected, terminal.Error);
            Assert.False(terminal.Result!.Ok);
            Assert.Equal("run-1", terminal.Result.RunId);
            Assert.Equal(Machine.Value, terminal.Result.ExecutedByMachineId);
        }
        else
        {
            var response = Deserialize(json, EngineeringWireJson.Default.ConnectedEngineeringResponse);
            Assert.False(response.Ok);
            Assert.Equal("timeout: " + expected, response.Error);
            Assert.Equal(Machine.Value, response.ExecutedByMachineId);
        }
    }

    [Fact]
    public async Task ARefusedRequestNeverReachesTheExecutorOnEitherPath()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = Engineering(new HangingEngineering(started), allow: false);
        var payload = Payload(new ConnectedEngineeringRequest("eng-2", "owner", "run-2", "intochat/intochat", "fix"));

        var unary = Deserialize(await handler.CallAsync(payload, Ct), EngineeringWireJson.Default.ConnectedEngineeringResponse);
        var frame = Assert.Single(await Collect(handler.StreamAsync(payload, Ct)));

        const string refusal = "consent-disabled: AllowConnectedEngineering is disabled on this PC.";
        Assert.Equal(refusal, unary.Error);
        Assert.True(frame.Done);
        Assert.Equal(refusal, Deserialize(frame.PayloadJson, EngineeringWireJson.Default.EngineeringStreamChunk).Result!.Error);
        Assert.False(started.Task.IsCompleted);
    }

    private MachineId Machine => new(Path.Combine(_root.Path, "machine-id"));

    private DeviceCapabilityReporter Reporter(ClientCodeSandboxConsentStore consent)
        => new(
            new CloudClient(new HttpClient(), new DeviceCredentials(new NoProtector(), Path.Combine(_root.Path, "link.bin")), _clock),
            [],
            Machine,
            _logger,
            _clock,
            consentStore: consent,
            engineeringConsent: consent);

    private SandboxSynapseHandler Sandbox(ILocalSandboxExecutor executor)
        => new(executor, Reporter(new ClientCodeSandboxConsentStore(initialAllow: true)), Machine, _logger, _clock);

    private EngineeringSynapseHandler Engineering(ILocalEngineeringExecutor executor, bool allow)
        => new(executor, Reporter(new ClientCodeSandboxConsentStore(initialAllow: true, initialAllowConnectedEngineering: allow)), Machine, _logger, _clock);

    private static ConnectedSandboxRequest NewSandboxJob() => new(
        JobId: "sb-1",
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

    private static string Payload(ConnectedSandboxRequest job) => JsonSerializer.Serialize(job, DeviceWireJson.Default.ConnectedSandboxRequest);

    private static string Payload(ConnectedEngineeringRequest job) => JsonSerializer.Serialize(job, EngineeringWireJson.Default.ConnectedEngineeringRequest);

    private static T Deserialize<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo) => JsonSerializer.Deserialize(json, typeInfo)!;

    private static async Task<List<RemoteSynapseFrame>> Collect(IAsyncEnumerable<RemoteSynapseFrame> frames)
    {
        var list = new List<RemoteSynapseFrame>();
        await foreach (var frame in frames)
        {
            list.Add(frame);
        }

        return list;
    }

    private sealed class ScriptedSandbox : IStreamingLocalSandboxExecutor
    {
        public Func<ConnectedSandboxRequest, ConnectedSandboxResponse>? Unary { get; init; }
        public SandboxStreamChunk[] Chunks { get; init; } = [];
        public Exception? ThrowAfterChunks { get; init; }
        public bool Hang { get; init; }
        public Action? OnStarted { get; init; }

        public async Task<ConnectedSandboxResponse> ExecuteAsync(ConnectedSandboxRequest request, CancellationToken ct = default)
        {
            OnStarted?.Invoke();
            if (Hang)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);
            }

            return Unary?.Invoke(request) ?? new ConnectedSandboxResponse(true, null, null, null);
        }

        public async IAsyncEnumerable<SandboxStreamChunk> ExecuteStreamingAsync(ConnectedSandboxRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            OnStarted?.Invoke();
            if (Hang)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);
            }

            foreach (var chunk in Chunks)
            {
                await Task.Yield();
                yield return chunk;
            }

            if (ThrowAfterChunks is not null)
            {
                throw ThrowAfterChunks;
            }
        }
    }

    private sealed class HangingEngineering(TaskCompletionSource started) : IStreamingLocalEngineeringExecutor
    {
        public async Task<ConnectedEngineeringResponse> ExecuteAsync(ConnectedEngineeringRequest request, CancellationToken ct = default)
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);
            return new ConnectedEngineeringResponse(true, request.RunId);
        }

        public async IAsyncEnumerable<EngineeringStreamChunk> ExecuteStreamingAsync(ConnectedEngineeringRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);
            yield break;
        }
    }

    private sealed class NoProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] key) => key;
        public byte[] Unprotect(byte[] stored) => stored;
    }

    private sealed class RecordingLogger : ILogger
    {
        private readonly List<Exception> _exceptions = [];

        public IReadOnlyList<Exception> Exceptions
        {
            get
            {
                lock (_exceptions)
                {
                    return [.. _exceptions];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null)
            {
                lock (_exceptions)
                {
                    _exceptions.Add(exception);
                }
            }
        }
    }
}
