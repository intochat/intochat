using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Tests.Support.Fakes.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Devices;

public sealed class LocalRuntimeSurveyFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void OllamaThenFoundryLocalThenTheRestByIdTakePrecedence()
    {
        var ordered = LocalRuntimeSurvey.Order(
        [
            new FakeLocalRuntime(RuntimeId.OpenAiCompat("zeta")),
            new FakeLocalRuntime(RuntimeId.SherpaOnnx),
            new FakeLocalRuntime(RuntimeId.FoundryLocal),
            new FakeLocalRuntime(RuntimeId.OpenAiCompat("alpha")),
            new FakeLocalRuntime(RuntimeId.Ollama),
        ]);

        Assert.Equal(
            ["ollama", "foundry-local", "openai-compat:alpha", "openai-compat:zeta", "sherpa-onnx"],
            ordered.Select(static r => r.Id.Value));
        Assert.Empty(LocalRuntimeSurvey.Order(null));
    }

    [Fact]
    public async Task ReadingKeepsPrecedenceAndListsOnlyReachableRuntimes()
    {
        var foundry = new FakeLocalRuntime(RuntimeId.FoundryLocal).WithInstalled(KnownModels.WhisperLargeV3Turbo);
        var ollama = new FakeLocalRuntime(RuntimeId.Ollama).WithInstalled(KnownModels.Gemma412B);
        var offline = new FakeLocalRuntime(RuntimeId.OpenAiCompat("lm"), reachable: false).WithInstalled(KnownModels.Kokoro82M);

        var readings = await LocalRuntimeSurvey.ReadAsync(LocalRuntimeSurvey.Order([offline, foundry, ollama]), Ct);

        Assert.Equal([RuntimeId.Ollama, RuntimeId.FoundryLocal, RuntimeId.OpenAiCompat("lm")], readings.Select(static r => r.Runtime.Id));
        Assert.Equal([KnownModels.Gemma412B.Id], readings[0].Installed.Select(static c => c.Id));
        Assert.False(readings[2].Probe.Reachable);
        Assert.Empty(readings[2].Installed);
    }

    [Fact]
    public async Task AFailingRuntimeReadsAsUnreachableAndEmpty()
    {
        var broken = new BrokenRuntime(RuntimeId.FoundryLocal);

        var probe = await LocalRuntimeSurvey.ProbeAsync(broken, Ct);

        Assert.Equal(new RuntimeStatus(RuntimeId.FoundryLocal, Reachable: false, Version: null, Endpoint: null), probe);
        Assert.Empty(await LocalRuntimeSurvey.InstalledAsync(broken, Ct));
        Assert.Empty(await LocalRuntimeSurvey.CatalogAsync(broken, Ct));
        Assert.Empty(await LocalRuntimeSurvey.LoadedAsync(broken, Ct));
        Assert.Single(await LocalRuntimeSurvey.ReadAsync([broken], Ct));
    }

    [Fact]
    public async Task OnlyTheCallersCancellationPropagates()
    {
        // A runtime's own timeout (an OperationCanceledException the caller did not ask for) reads as unreachable.
        var timingOut = new BrokenRuntime(RuntimeId.Ollama, () => new TaskCanceledException("HttpClient timeout"));
        Assert.False((await LocalRuntimeSurvey.ProbeAsync(timingOut, Ct)).Reachable);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var cancelling = new BrokenRuntime(RuntimeId.Ollama, () => new OperationCanceledException(cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LocalRuntimeSurvey.ProbeAsync(cancelling, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LocalRuntimeSurvey.InstalledAsync(cancelling, cancelled.Token));
    }

    private sealed class BrokenRuntime(RuntimeId id, Func<Exception>? failure = null) : ILocalRuntime
    {
        private Exception Failure() => failure?.Invoke() ?? new InvalidOperationException("runtime down");

        public RuntimeId Id => id;

        public Task<RuntimeStatus> Probe(CancellationToken ct) => Task.FromException<RuntimeStatus>(Failure());

        public IAsyncEnumerable<ModelCard> Catalog(CancellationToken ct) => Throwing();

        public IAsyncEnumerable<ModelCard> Installed(CancellationToken ct) => Throwing();

        public Task<IReadOnlyCollection<ModelId>> Loaded(CancellationToken ct) => Task.FromException<IReadOnlyCollection<ModelId>>(Failure());

        public IAsyncEnumerable<InstallProgress> Install(ModelId id, CancellationToken ct) => throw new NotSupportedException();

        public Task Remove(ModelId id, CancellationToken ct) => throw new NotSupportedException();

        public IChatClient Chat(ModelId id) => throw new NotSupportedException();

        private async IAsyncEnumerable<ModelCard> Throwing()
        {
            await Task.CompletedTask;
            if (Failure() is { } error)
            {
                throw error;
            }
            yield break;
        }
    }
}
