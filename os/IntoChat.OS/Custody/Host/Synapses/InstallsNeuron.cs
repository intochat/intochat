using System.Runtime.CompilerServices;
using IntoChat.Confirmation;
using IntoChat.Host;
using IntoChat.Invocation;

namespace IntoChat.Units;

internal static class InstallsBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<IInstalls>(
            "synapse.installs",
            siloResolver: null,
            inMemoryFactory: static (sp, id) => new InstallsNeuron(id, sp));
    }
}

[Signal("synapse.bindings-updated")]
internal sealed record InstalledBindingsUpdated(string Alias) : Signal;

public sealed class InstallsNeuron(NeuronId id, IServiceProvider services)
    : OsStateServiceBase<InstallsState>(id, services), IInstalls
{
    public Task<InstallOutcome> Install(InstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new InstallOutcome(InstallStatus.Refused, string.Empty, $"no synapse app '{request.Alias}'"));
    }

    public Task<string?> Validate(InstallRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<string?>($"no synapse app '{request.Alias}'");
    }

    public Task Rewire(string alias, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public async Task CancelPending(string alias, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ct.ThrowIfCancellationRequested();
        var (next, signals) = State.CancelPendingForAlias(alias, "superseded");
        if (signals.Length == 0) { return; }
        await Save(next, signals).ConfigureAwait(true);
    }

    public async Task Retire(string alias, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ct.ThrowIfCancellationRequested();
        var (afterPending, signals) = State.CancelPendingForAlias(alias, "retired");
        if (signals.Length > 0)
        {
            await Save(afterPending, signals).ConfigureAwait(true);
        }

        if (State.FindRecord(alias) is not null)
        {
            await Save(State.RemoveRecord(alias), [new Retired(alias)]).ConfigureAwait(true);
        }
    }

    public Task Uninstall(string alias, CancellationToken ct = default) => Retire(alias, ct);

    public async Task SetBindings(string alias, IReadOnlyDictionary<string, string> bindings, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(bindings);
        ct.ThrowIfCancellationRequested();
        await Save(State.SetBindings(alias, bindings, Clock.GetUtcNow()), [new InstalledBindingsUpdated(alias)]).ConfigureAwait(true);
    }

    public Task<InstallRecord?> Describe(string alias, CancellationToken ct) => Task.FromResult(State.FindRecord(alias));
    public Task<IReadOnlyList<InstallRecord>> List(CancellationToken ct) => Task.FromResult(State.Records);
    public Task<IReadOnlyList<PendingInstall>> Pending(CancellationToken ct) => Task.FromResult(State.Pending);
}
