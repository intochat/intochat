using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Neurons;

namespace DigitalBrain.Identity.Local.Directory;

[Neuron(ISessionStore.Type)]
public sealed class SessionsNeuron(TimeProvider? clock = null) : Neuron<SessionBook>, ISessionStore
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<Session> Start(string tokenHash, string brainId, string principalId, DateTimeOffset expiresAt)
    {
        var (next, session, facts) = State.Start(tokenHash, brainId, principalId, expiresAt, _clock.GetUtcNow());
        await Save(next, facts).ConfigureAwait(true);
        return session;
    }

    public async Task End(string tokenHash)
    {
        var (next, facts) = State.End(tokenHash);
        if (ReferenceEquals(next, State)) { return; }
        if (facts.Length > 0) { await Save(next, facts).ConfigureAwait(true); }
        else { await Store(next).ConfigureAwait(true); }
    }

    public Task<Session?> Find(string tokenHash) => Task.FromResult(State.Find(tokenHash, _clock.GetUtcNow()));
}
