using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// The only path to a call archive. Local reads/writes run as the brain that owns the archive; a
/// participant pulling a hosted record runs as itself and enters the host's module scope, mirroring
/// how the call-room repository reaches a foreign host brain.
/// </summary>
internal sealed class CallArchiveGateway(
    INeuronProxies brains,
    ICallerAmbient? callers = null,
    EdgeAuthority? edge = null)
{
    public async Task SaveHostedAsync(
        BrainId host,
        CallRecordDto record,
        CallShareDto[] shares,
        CancellationToken ct)
    {
        Require(host);
        await Proxy(host).SaveHostedAsync(record, shares, ct).ConfigureAwait(false);
    }

    public async Task<CallShareDto[]> PendingAsync(BrainId host, BrainId participant, CancellationToken ct)
    {
        Require(participant);
        using var scope = EnterHost(host);
        return await Proxy(host).PendingForAsync(participant, ct).ConfigureAwait(false);
    }

    public async Task<CallRecordDto?> ReadSharedAsync(
        BrainId host,
        string callId,
        BrainId participant,
        CancellationToken ct)
    {
        Require(participant);
        using var scope = EnterHost(host);
        return await Proxy(host).ReadForAsync(callId, participant, ct).ConfigureAwait(false);
    }

    public async Task MarkDeliveredAsync(
        BrainId host,
        string shareId,
        BrainId participant,
        CancellationToken ct)
    {
        Require(participant);
        using var scope = EnterHost(host);
        await Proxy(host).MarkDeliveredAsync(shareId, ct).ConfigureAwait(false);
    }

    public async Task ImportLocalAsync(BrainId brain, CallRecordDto record, CancellationToken ct)
    {
        Require(brain);
        await Proxy(brain).ImportAsync(record, ct).ConfigureAwait(false);
    }

    public async Task<CallRecordDto?> ReadLocalAsync(BrainId brain, string callId, CancellationToken ct)
    {
        Require(brain);
        return await Proxy(brain).ReadAsync(callId, ct).ConfigureAwait(false);
    }

    public async Task<CallArchiveItem[]> ListLocalAsync(BrainId brain, int take, CancellationToken ct)
    {
        Require(brain);
        return await Proxy(brain).ListAsync(take, ct).ConfigureAwait(false);
    }

    private ICallArchive Proxy(BrainId brain) => brains.Get<ICallArchive>(ICallArchive.IdOf(brain));

    private void Require(BrainId brain)
    {
        var caller = callers?.Current
            ?? throw new UnauthorizedAccessException("The call archive needs a stamped caller.");
        if (!string.Equals(caller.Brain.Value, brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                $"Call archive '{brain.Value}' is not reachable by '{caller.Brain.Value}'.");
        }
    }

    private IDisposable? EnterHost(BrainId host)
        => edge is not null && callers?.Current is { } current && current.Brain != host
            ? edge.Enter(edge.Module(ICallArchive.Type, host))
            : null;
}
