using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.Options;
using OrleansSdk = Orleans;

namespace DigitalBrain.Runtime.Orleans.Signalling;

[Neuron(SessionSynapses.NeuronType)]
internal sealed class SessionSynapseNeuron(IOptions<SessionSynapseOptions> options, RuntimeClock clock, JournalPayloads payloads,
    IOptions<OrleansSdk.Configuration.SiloMessagingOptions> messaging, DeliveryCounters? counters = null)
    : Neuron, ISessionSynapses, ISignalSink, IEphemeralSink
{
    internal const string SweepTimer = "session.ttl";

    private readonly SessionSynapseOptions _options = options.Value;
    private readonly TimeSpan _wait = Min(options.Value.NextTimeout, messaging.Value.ResponseTimeout * 2 / 3);
    private readonly List<SessionSignal> _pending = [];
    private SessionBatch? _outstanding;
    private long _issued;
    private DateTimeOffset _lastAck;
    private TaskCompletionSource? _wake;
    private readonly Dictionary<string, Admission> _admissions = new(StringComparer.Ordinal);
    private int _admitting;
    private long _generation;
    private bool _ended;
    private static readonly TimeSpan AdmissionLifetime = TimeSpan.FromMinutes(1);

    private HostNeuronContext Host => (HostNeuronContext)Context;

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        _lastAck = clock.Now;
        Context.Timers.Start(SweepTimer, _options.SessionSweepEvery, _options.SessionSweepEvery);
        return Task.CompletedTask;
    }

    public async Task<string> PrepareSubscription(NeuronId source, string[] aliases)
    {
        aliases = Host.ValidateAliases(source, aliases);
        if (_ended) { throw new InvalidOperationException("This session has ended."); }
        PruneAdmissions();
        if (_admissions.Count >= _options.MaxSessionSynapses || _admitting >= _options.MaxSessionSynapses)
        { throw new SessionLimitException($"Session {Id} has the maximum number of pending admissions."); }
        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var admission = new Admission(source, aliases, _generation, Context.Caller, Host.Caller, clock.Now + AdmissionLifetime);
        _admissions.Add(ticket, admission);
        _ = AskAdmission(admission);
        try
        {
            await admission.Ready.Task.ConfigureAwait(true);
            if (_ended || admission.Generation != _generation || !_admissions.ContainsKey(ticket))
            { throw new InvalidOperationException("The subscription admission is no longer valid."); }
            admission.Approved = true;
            return ticket;
        }
        catch
        {
            _ = _admissions.Remove(ticket);
            throw;
        }
    }

    public async Task CommitSubscription(string ticket)
    {
        PruneAdmissions();
        if (string.IsNullOrEmpty(ticket) || !_admissions.TryGetValue(ticket, out var admission) || !admission.Approved
            || _ended || admission.Generation != _generation || !SameCaller(admission.Principal, Context.Caller)
            || !string.Equals(admission.Caller, Host.Caller, StringComparison.Ordinal))
        { throw new UnauthorizedAccessException("The subscription admission ticket is not valid for this caller and session."); }
        _ = _admissions.Remove(ticket);
        var held = Host.Delivery.Subscriptions.Entries;
        if (held.Count >= _options.MaxSessionSynapses && !held.Exists(entry => entry.Source == admission.Source))
        {
            throw new SessionLimitException($"Session {Id} holds {held.Count} synapses, the most a session may ({_options.MaxSessionSynapses}).");
        }
        await Host.Delivery.Ensure(admission.Source, admission.Aliases, clock.Now).ConfigureAwait(true);
    }

    public Task Unsubscribe(NeuronId source)
    {
        foreach (var ticket in _admissions.Where(pair => pair.Value.Source == source).Select(pair => pair.Key).ToArray())
        { Invalidate(ticket); }
        return Host.Delivery.Remove(source);
    }

    public async Task<SessionBatch?> Next(long acked, CancellationToken cancellationToken)
    {
        if (_ended) { return null; }
        _lastAck = clock.Now;
        if (_outstanding is { } sent)
        {
            if (acked < sent.Number) { return sent; }
            _outstanding = null;
        }

        if (!await WaitForPendingAsync(cancellationToken).ConfigureAwait(true))
        {
            return _outstanding;
        }

        var take = _pending.Take(_options.MaxBatchSignals).ToArray();
        _pending.RemoveRange(0, take.Length);
        _outstanding = new SessionBatch(++_issued, take);
        return _outstanding;
    }

    private async Task<bool> WaitForPendingAsync(CancellationToken cancellationToken)
    {
        var until = clock.Now + _wait;
        while (_pending.Count == 0)
        {
            if (_ended) { return false; }
            var left = until - clock.Now;
            if (left <= TimeSpan.Zero) { return false; }
            _wake ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(left);
            try { await _wake.Task.WaitAsync(limit.Token).ConfigureAwait(true); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
            if (_outstanding is not null) { return true; }
        }
        return true;
    }

    public async Task End()
    {
        _ended = true;
        _generation++;
        foreach (var ticket in _admissions.Keys.ToArray()) { Invalidate(ticket); }
        foreach (var entry in Host.Delivery.Subscriptions.Entries.ToList())
        {
            if (entry.IsBrainWide || entry.Source is null) { await Host.Delivery.RemoveBrainWide().ConfigureAwait(true); }
            else { await Host.Delivery.Remove(entry.Source.Value).ConfigureAwait(true); }
        }
        _pending.Clear();
        _outstanding = null;
        Wake();
        Context.Timers.Stop(SweepTimer);
        Host.DeactivateOnIdle();
    }

    public Task Deliver(JournaledSignal item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_pending.Count >= _options.MaxPendingSignals)
        {
            throw new SessionLimitException($"Session {Id} has {_pending.Count} signals waiting for Next; delivery resumes after an ack.");
        }
        Enqueue(item);
        return Task.CompletedTask;
    }

    public Task Offer(JournaledSignal item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_ended) { return Task.CompletedTask; }
        if (_pending.Count >= _options.MaxPendingSignals)
        {
            counters?.EphemeralOfferDropped();
            return Task.CompletedTask;
        }
        Enqueue(item);
        return Task.CompletedTask;
    }

    private void Enqueue(JournaledSignal item)
    {
        var encoded = payloads.EncodeSignal(item.Signal);
        using var json = JsonDocument.Parse(encoded.Json);
        _pending.Add(new SessionSignal(item.Publisher.ToString(), item.Sequence, encoded.Type, json.RootElement.Clone(), item.At, item.TraceId, item.CausationId));
        Wake();
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (name != SweepTimer || clock.Now - _lastAck < _options.SessionTtl) { return; }
        await End().ConfigureAwait(true);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private void PruneAdmissions()
    {
        foreach (var ticket in _admissions.Where(pair => pair.Value.Expires <= clock.Now).Select(pair => pair.Key).ToArray())
        { Invalidate(ticket); }
    }

    private void Invalidate(string ticket)
    {
        if (_admissions.Remove(ticket, out var admission))
        { _ = admission.Ready.TrySetException(new InvalidOperationException("The subscription admission is no longer valid.")); }
    }

    private async Task AskAdmission(Admission admission)
    {
        _admitting++;
        try
        {
            await Host.Admission.Admit(Id, admission.Source, admission.Aliases).ConfigureAwait(true);
            _ = admission.Ready.TrySetResult();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { _ = admission.Ready.TrySetException(error); }
        finally { _admitting--; }
    }

    private static bool SameCaller(Caller? a, Caller? b) => a?.Actor == b?.Actor && a?.Brain == b?.Brain;

    private sealed record Admission(NeuronId Source, string[] Aliases, long Generation, Caller? Principal, string Caller, DateTimeOffset Expires)
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Approved { get; set; }
    }

    private void Wake()
    {
        var wake = _wake;
        _wake = null;
        _ = wake?.TrySetResult();
    }
}
