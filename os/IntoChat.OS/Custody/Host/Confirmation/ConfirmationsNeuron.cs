using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Host;
using IntoChat.Invocation;
using IntoChat.State;

namespace IntoChat.Confirmation;

internal static class ConfirmationsBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IConfirmations>(
            IConfirmations.NeuronType,
            static (sp, id) => new ConfirmationsNeuron(id, sp));
    }
}

[ExportableState]
public sealed record ConfirmationsState
{
    public const int MaxEntries = 50;
    public const int PendingLimit = 20;

    public long Revision { get; init; }
    public ConfirmationSlot[] Entries { get; init; } = [];
}

public sealed record ConfirmationSlot(
    ConfirmationRequested Requested,
    ConfirmationAnswer? Answer = null);

public sealed class ConfirmationsNeuron(NeuronId id, IServiceProvider services)
    : OsStateServiceBase<ConfirmationsState>(id, services), IConfirmations
{
    public const string NeuronType = IConfirmations.NeuronType;
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromDays(7);

    public async Task Request(ConfirmationRequest request)
    {
        Validate(request);
        RequireCaller();
        var now = Clock.GetUtcNow();
        if (State.Entries.Any(e => e.Requested.Request.Id == request.Id)) { return; }
        if (State.Entries.Count(e => e.Answer is null && e.Requested.ExpiresAt > now) >= ConfirmationsState.PendingLimit)
        {
            throw new InvalidOperationException($"Too many pending confirmations ({ConfirmationsState.PendingLimit}).");
        }

        var timeout = request.Timeout is { } t && t > TimeSpan.Zero && t < MaxTimeout ? t : ConfirmationRequest.DefaultTimeout;
        var requested = new ConfirmationRequested(request with { Timeout = timeout }, now + timeout);
        var entries = Bound([.. State.Entries, new ConfirmationSlot(requested)]);
        await Save(State with { Revision = State.Revision + 1, Entries = entries }, [requested]).ConfigureAwait(true);
    }

    public Task<ConfirmationAnswer?> Get(string id)
    {
        var now = Clock.GetUtcNow();
        var slot = State.Entries.FirstOrDefault(e => e.Requested.Request.Id == id);
        if (slot is null) { return Task.FromResult<ConfirmationAnswer?>(null); }
        if (slot.Answer is not null) { return Task.FromResult<ConfirmationAnswer?>(slot.Answer); }
        return Task.FromResult(slot.Requested.ExpiresAt <= now ? new ConfirmationAnswer(id, false) : null);
    }

    public async Task Cancel(string id)
    {
        RequireOwnBrain();
        await FinishAsync(id, new ConfirmationAnswer(id, false)).ConfigureAwait(true);
    }

    public Task<ConfirmationRequested[]> Pending()
    {
        RequireOwnBrain();
        var now = Clock.GetUtcNow();
        ConfirmationRequested[] pending = [.. State.Entries.Where(e => e.Answer is null && e.Requested.ExpiresAt > now).Select(e => e.Requested)];
        return Task.FromResult(pending);
    }

    public async Task Answer(string id, bool approved, int? selectedOption = null)
    {
        RequireOwnerInPerson();
        var now = Clock.GetUtcNow();
        var slot = State.Entries.FirstOrDefault(e => e.Requested.Request.Id == id && e.Answer is null && e.Requested.ExpiresAt > now);
        if (slot is null) { return; }

        string? selectedText = null;
        if (selectedOption is { } idx)
        {
            var options = slot.Requested.Request.Options;
            if (options is null || idx < 0 || idx >= options.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(selectedOption), idx, "Invalid option index.");
            }
            selectedText = options[idx];
            approved = true;
        }

        await FinishAsync(id, new ConfirmationAnswer(id, approved, selectedOption, selectedText)).ConfigureAwait(true);
    }

    private async Task FinishAsync(string id, ConfirmationAnswer answer)
    {
        var index = Array.FindIndex(State.Entries, e => e.Requested.Request.Id == id);
        if (index < 0 || State.Entries[index].Answer is not null) { return; }

        var entries = State.Entries.ToArray();
        entries[index] = entries[index] with { Answer = answer };
        var signal = new ConfirmationAnswered(answer, Clock.GetUtcNow());
        await Save(State with { Revision = State.Revision + 1, Entries = Bound(entries) }, [signal]).ConfigureAwait(true);
    }

    private static void Validate(ConfirmationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ConfirmationRequest.IsValidId(request.Id)) { throw new ArgumentException("Invalid confirmation id.", nameof(request)); }
        if (request.Options is { Length: > 0 } opts && request.RecommendedOption is { } rec && (rec < 0 || rec >= opts.Length))
        {
            throw new ArgumentOutOfRangeException(nameof(request), rec, "Recommended option out of range.");
        }
    }

    private static ConfirmationSlot[] Bound(ConfirmationSlot[] entries)
    {
        if (entries.Length <= ConfirmationsState.MaxEntries) { return entries; }
        var pending = entries.Where(e => e.Answer is null).ToList();
        var keepCompleted = Math.Max(0, ConfirmationsState.MaxEntries - pending.Count);
        var completed = entries.Where(e => e.Answer is not null).TakeLast(keepCompleted);
        var kept = new HashSet<string>(completed.Select(e => e.Requested.Request.Id), StringComparer.Ordinal);
        return [.. entries.Where(e => e.Answer is null || kept.Contains(e.Requested.Request.Id))];
    }

    private Caller RequireOwnBrain()
        => RequireSameBrain(() => new UnauthorizedAccessException("This confirmation belongs to another brain."));

    private void RequireOwnerInPerson()
    {
        var caller = RequireOwnBrain();
        var ownerHere = caller is { Actor: Actor.Person { Principal.Length: > 0 } p, Conversation: null }
            && !Capabilities.AppPrincipal.IsApp(p.Principal)
            && !caller.RemoteVerified
            && caller.IsOwnerPresent;
        if (!ownerHere)
        {
            throw new UnauthorizedAccessException("Only the brain's owner, in person, may answer confirmations.");
        }
    }
}
