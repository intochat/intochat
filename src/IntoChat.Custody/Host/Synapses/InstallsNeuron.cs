using System.Reflection;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.Contracts;
using IntoChat.Host.Runtime;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Units;

internal static class InstallsHelper
{
    public static bool CheckResolved(SynapseCatalog? source, string alias, string expectedHash, out SynapseNeeds? needs, out string? denyReason)
    {
        if (source is null || !source.States.ContainsKey(alias)) { needs = null; denyReason = "unknown alias"; return false; }
        needs = source.NeedsOf(alias);
        if (!string.Equals(needs.Hash(), expectedHash, StringComparison.Ordinal)) { needs = null; denyReason = "superseded"; return false; }
        denyReason = null;
        return true;
    }
}

[Signal("synapse.bindings-updated")]
internal sealed record InstalledBindingsUpdated(string Alias) : Signal;

[Neuron("synapse.installs")]
public sealed partial class InstallsNeuron(ISynapseCatalogSource catalog) : Neuron<InstallsState>, IInstalls
{
    public async Task<InstallOutcome> Install(InstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (sentence, problem, sourceCatalog) = await Check(request, ct).ConfigureAwait(true);
        if (problem is not null) { return new InstallOutcome(InstallStatus.Refused, sentence, problem); }
        var (alias, bindings) = (request.Alias, request.Bindings ?? new Dictionary<string, string>());
        var needs = sourceCatalog!.NeedsOf(alias);
        var hash = needs.Hash();
        if (State.FindRecord(alias) is { } existing && existing.NeedsHash == hash)
        {
            var status = InstallStatus.Unchanged;
            if (!InstallsState.HasSameBindings(existing.Bindings, bindings)) { await Save(State.Rebind(existing, bindings), [new Installed(alias, hash)]).ConfigureAwait(true); status = InstallStatus.Updated; }
            return new InstallOutcome(status, sentence, await Wire(alias, ct, sourceCatalog).ConfigureAwait(true));
        }
        var plan = new ConfirmationRequest($"install:{alias}:{Guid.NewGuid():N}", alias, sentence, alias, ApproveLabel: "Allow", DenyLabel: "Deny");
        var pending = new PendingInstall(plan.Id, alias, new Dictionary<string, string>(bindings, StringComparer.Ordinal), hash, sentence);
        await Save(State.StagePending(pending), [new InstallRequested(alias, plan.Id)]).ConfigureAwait(true);
        using (EnterConfirmationScope())
        {
            await Context.Get<IConfirmations>(IConfirmations.Of(Id.Brain)).Request(plan).ConfigureAwait(true);
        }

        return new InstallOutcome(InstallStatus.Pending, sentence, plan.Id);
    }

    public Task<string?> Validate(InstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(Check(request).Problem);
    }

    private (string Sentence, string? Problem, SynapseCatalog? Source) Check(InstallRequest request)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var alias = request.Alias;
        var source = alias is not null && catalog.Static.States.ContainsKey(alias) ? catalog.Static : null;
        if (alias is null || source is null)
        {
            return (string.Empty, $"no synapse app '{alias}'", null);
        }
        return (source.NeedsOf(alias).Sentence(), null, source);
    }

    private Task<(string Sentence, string? Problem, SynapseCatalog? Source)> Check(InstallRequest request, CancellationToken ct)
    {
        _ = ct;
        return Task.FromResult(Check(request));
    }

    [On]
    public async Task OnAnswered(ConfirmationAnswered answered, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(answered);
        ArgumentNullException.ThrowIfNull(catalog);
        if (State.FindPendingByPlan(answered.Answer.Id) is not { } pending) { return; }
        if (!answered.Answer.Approved)
        {
            await Save(State.RemovePendingPlan(pending.PlanId), [new InstallDenied(pending.Alias, pending.PlanId, "denied")]).ConfigureAwait(true);
            return;
        }
        var alias = pending.Alias;
        var source = catalog.Static.States.ContainsKey(alias) ? catalog.Static : null;
        if (!InstallsHelper.CheckResolved(source, alias, pending.NeedsHash, out var needs, out var denyReason))
        {
            await Save(State.RemovePendingPlan(pending.PlanId), [new InstallDenied(alias, pending.PlanId, denyReason!)]).ConfigureAwait(true);
            return;
        }
        _ = await Wire(alias, ct, source).ConfigureAwait(true);
        await Save(State.CompleteInstall(pending, needs!, Context.Time.GetUtcNow()), [new Installed(alias, pending.NeedsHash)]).ConfigureAwait(true);
    }

    public async Task Rewire(string alias, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alias);
        if (State.FindRecord(alias) is null) { return; }
        var source = catalog.Static.States.ContainsKey(alias) ? catalog.Static : null;
        if (source is not null)
        {
            _ = await Wire(alias, ct, source).ConfigureAwait(true);
        }
    }

    public async Task CancelPending(string alias, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alias);
        var (next, signals) = State.CancelPendingForAlias(alias, "superseded");
        if (signals.Length == 0) { return; }
        await Save(next, signals).ConfigureAwait(true);
    }

    public async Task Retire(string alias, CancellationToken ct)
    {
        _ = ct;
        var (afterPending, signals) = State.CancelPendingForAlias(alias, "retired");
        if (signals.Length > 0)
        {
            await Save(afterPending, signals).ConfigureAwait(true);
        }
        if (State.FindRecord(alias) is not null)
        {
            await UnwireAsync(alias, ct).ConfigureAwait(true);
            await Save(State.RemoveRecord(alias), [new Retired(alias)]).ConfigureAwait(true);
        }
    }

    public Task Uninstall(string alias, CancellationToken ct = default) => Retire(alias, ct);

    public async Task SetBindings(string alias, IReadOnlyDictionary<string, string> bindings, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(bindings);
        await Save(State.SetBindings(alias, bindings, Context.Time.GetUtcNow()), [new InstalledBindingsUpdated(alias)]).ConfigureAwait(true);
    }

    [Orleans.Concurrency.ReadOnly]
    public Task<InstallRecord?> Describe(string alias, CancellationToken ct) => Task.FromResult(State.FindRecord(alias));

    [Orleans.Concurrency.ReadOnly]
    public Task<IReadOnlyList<InstallRecord>> List(CancellationToken ct) => Task.FromResult(State.Records);

    [Orleans.Concurrency.ReadOnly]
    public Task<IReadOnlyList<PendingInstall>> Pending(CancellationToken ct) => Task.FromResult(State.Pending);

    protected override Task OnActivate(CancellationToken cancellationToken)
        => Context.Wires.Ensure<ConfirmationAnswered>(IConfirmations.Of(Id.Brain));

    private async Task<string?> Wire(string alias, CancellationToken ct, SynapseCatalog? sourceCatalog = null)
    {
        var unitType = Context.ClassOf(alias);
        var target = new NeuronId(Id.Brain, alias, "default");
        var registry = (Context as INeuronSeat)?.Services.GetService<HostWireRegistry>();
        var brain = Context.Brain;
        var wiredSignals = new HashSet<string>(StringComparer.Ordinal);

        if (unitType is not null)
        {
            foreach (var react in unitType.GetCustomAttributes<ReactsAttribute>(inherit: true))
            {
                var sourceType = ResolveNeuronType(react.Source);
                if (string.IsNullOrWhiteSpace(sourceType)) { continue; }
                var signalName = HostWireRegistry.NameOfSignalType(react.Signal);
                var wireId = $"unit:{alias}:{sourceType}:{signalName}";
                var sourceTarget = NeuronTarget.OfType(sourceType);
                registry?.Upsert(Id.Brain, wireId, sourceTarget, signalName, target);
                if (brain is not null)
                {
                    await brain.ConnectAsync(new WeightedSynapse(new SynapseId(wireId), sourceTarget, (NeuronTarget)target, 1f, signalType: signalName), ct).ConfigureAwait(true);
                }
                wiredSignals.Add(signalName);
            }
        }

        if (sourceCatalog is not null && sourceCatalog.States.ContainsKey(alias))
        {
            var descriptors = sourceCatalog.For(alias);
            for (var i = 0; i < descriptors.Count; i++)
            {
                var descriptor = descriptors[i];
                if (descriptor.Kind != SynapseKind.Reaction) { continue; }
                var signalName = descriptor.Signal is { } sigType && sigType != typeof(SignalEnvelope)
                    ? HostWireRegistry.NameOfSignalType(sigType)
                    : descriptor.SignalAlias;
                if (string.IsNullOrWhiteSpace(signalName) || !wiredSignals.Add(signalName)) { continue; }
                var wireId = $"unit:{alias}:*:{signalName}";
                registry?.Upsert(Id.Brain, wireId, NeuronTarget.All, signalName, target);
                if (brain is not null)
                {
                    await brain.ConnectAsync(new WeightedSynapse(new SynapseId(wireId), NeuronTarget.All, (NeuronTarget)target, 1f, signalType: signalName), ct).ConfigureAwait(true);
                }
            }
        }

        return null;
    }

    private async Task UnwireAsync(string alias, CancellationToken ct)
    {
        var target = new NeuronId(Id.Brain, alias, "default");
        var prefix = $"unit:{alias}:";
        var registry = (Context as INeuronSeat)?.Services.GetService<HostWireRegistry>();
        var removed = registry?.RemoveByTarget(Id.Brain, target, id => id.StartsWith(prefix, StringComparison.Ordinal)) ?? [];
        if (Context.Brain is { } brain)
        {
            for (var i = 0; i < removed.Count; i++)
            {
                await brain.DisconnectAsync(new SynapseId(removed[i]), ct).ConfigureAwait(true);
            }
        }
    }

    private IDisposable? EnterConfirmationScope()
    {
        if (Context.Caller is not { Actor: Actor.Agent } && Context.Caller?.IsApp != true)
        {
            return null;
        }

        var edge = (Context as INeuronSeat)?.Services.GetService<CallerAuthority>();
        return edge?.EnterKernel(Id.Brain);
    }

    private static string? ResolveNeuronType(Type source)
        => source.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? DefaultNeuronTypeAttribute.Of(source)
            ?? source.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
}
