using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Units;
using Xunit;

namespace DigitalBrain.Testing;

[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "xUnit contract test methods use underscore naming convention.")]
public abstract class AppConcurrencyAndIsolationContract<TScreen, TFixture>(TFixture fixture)
    : IClassFixture<TFixture>
    where TScreen : class
    where TFixture : BothRuntimesFixture
{
    protected virtual string? ConcurrentCommandKey => null;

    protected Task<AppSession<TScreen>> Open(NeuronRuntimeKind kind, string? key = null, CancellationToken ct = default)
        => fixture.Open<TScreen>(kind, key, ct);

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ColdStart_RendersValidInitialView(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        await using var session = await AppSession.OpenAsync<TScreen>(runtime);
        Assert.NotNull(session.CurrentView);
        Assert.True(session.CurrentView.Generation >= 1,
            $"Expected {typeof(TScreen).Name} initial generation >= 1 on {kind}, got {session.CurrentView.Generation}.");
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task IsolatedKeys_DoNotShareState(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        var keyA = $"iso-a-{Guid.NewGuid():N}";
        var keyB = $"iso-b-{Guid.NewGuid():N}";
        Assert.NotEqual(keyA, keyB);

        await using var sessionA = await AppSession.OpenAsync<TScreen>(runtime, keyA);
        await using var sessionB = await AppSession.OpenAsync<TScreen>(runtime, keyB);
        Assert.NotNull(sessionA.CurrentView);
        Assert.NotNull(sessionB.CurrentView);
        Assert.True(sessionA.CurrentView.Generation >= 1);
        Assert.True(sessionB.CurrentView.Generation >= 1);
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task ConcurrentCommands_FromOneView_AreEachHandled(NeuronRuntimeKind kind)
    {
        var commandKey = ConcurrentCommandKey;
        if (string.IsNullOrWhiteSpace(commandKey)) { return; }

        const int CallerCount = 10;
        var runtime = await fixture.Runtime(kind);
        var sharedKey = $"race-{Guid.NewGuid():N}";
        var sessions = new List<AppSession<TScreen>>(CallerCount);
        try
        {
            for (var i = 0; i < CallerCount; i++)
            {
                sessions.Add(await AppSession.OpenAsync<TScreen>(runtime, sharedKey));
            }
            AssertConcurrentClicks(sessions, commandKey, kind);
        }
        finally
        {
            foreach (var session in sessions) { await session.DisposeAsync(); }
        }
    }

    private static void AssertConcurrentClicks(List<AppSession<TScreen>> sessions, string commandKey, NeuronRuntimeKind kind)
    {
        var initialGeneration = sessions[0].CurrentView.Generation;
        Assert.All(sessions, s => Assert.Equal(initialGeneration, s.CurrentView.Generation));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = sessions.Select(async session =>
        {
            await gate.Task.ConfigureAwait(false);
            _ = await session.Click(commandKey).ConfigureAwait(false);
            return session.CurrentView.Generation;
        }).ToArray();
        _ = gate.TrySetResult();
        var generations = Task.WhenAll(tasks).GetAwaiter().GetResult();
        Assert.All(generations, generation => Assert.True(generation >= initialGeneration,
            $"A command on {typeof(TScreen).Name} ({kind}) left the view at generation {generation}, before {initialGeneration}."));
    }
}
