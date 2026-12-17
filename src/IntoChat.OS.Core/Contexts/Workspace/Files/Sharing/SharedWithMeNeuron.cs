using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[ExportableState]
internal sealed partial class SharedWithMeRecord
{
    public SharedPointer[] Pointers { get; set; } = [];
}

[Neuron(SharedWithMeDefaults.TypeName)]
internal sealed partial class SharedWithMeNeuron(IServiceProvider services, ILogger<SharedWithMeNeuron> logger) : Neuron<SharedWithMeRecord>, ISharedWithMe
{
    private IBrainOwners Owners => services.GetRequiredService<IBrainOwners>();

    public async Task<SharedPointer> Add(string ownerBrain, string shareId)
    {
        await Person();
        var share = await Door(ownerBrain).Describe(shareId);
        var owner = await Owners.OwnerAccount(new DigitalBrain.BrainId(ownerBrain)) ?? string.Empty;
        var pointer = new SharedPointer(ownerBrain, owner, share.Id, share.Path, share.IsFolder, share.Role);
        await Store(new SharedWithMeRecord { Pointers = [.. Others(ownerBrain, shareId), pointer] });
        return pointer;
    }

    public async Task<SharedPointer[]> Refresh()
    {
        await Person();
        var friends = await Get<IFriends>(FriendsDefaults.Id(Id.Brain.Value)).List();
        var pointers = new List<SharedPointer>();
        foreach (var friend in friends)
        {
            await CollectFriendSharesAsync(friend.Brain.Value, friend.Account.Value, pointers);
        }

        await Store(new SharedWithMeRecord { Pointers = [.. pointers] });
        return State.Pointers;
    }

    private async Task CollectFriendSharesAsync(string friendBrain, string friendAccount, List<SharedPointer> pointers)
    {
        try
        {
            var shares = await Door(friendBrain).SharedWithCaller();
            pointers.AddRange(shares.Select(share => new SharedPointer(friendBrain, friendAccount, share.Id, share.Path, share.IsFolder, share.Role)));
        }
        catch (UnauthorizedAccessException refused)
        {
            await PublishOperationFaultAsync("shared-with-me.door", refused).ConfigureAwait(true);
        }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
            pointers.AddRange(State.Pointers.Where(pointer => pointer.OwnerBrain == friendBrain));
        }
    }

    private async Task PublishOperationFaultAsync(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new OperationFaulted(operation, "shared-with-me.read", Retryable: true, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_publishing_fault(logger, publishError, operation);
        }
    }

    public async Task Forget(string ownerBrain, string shareId)
    {
        await Person();
        await Drop(ownerBrain, shareId);
    }

    public async Task<SharedPointer[]> Pointers()
    {
        await Person();
        return State.Pointers;
    }

    public Task<SharedEntry[]> List(string ownerBrain, string shareId, string? relativePath)
        => Through(ownerBrain, shareId, door => door.List(shareId, relativePath));

    public Task<byte[]?> Read(string ownerBrain, string shareId, string? relativePath)
        => Through(ownerBrain, shareId, door => door.Read(shareId, relativePath));

    public Task<SharedEntry> Write(string ownerBrain, string shareId, string relativePath, byte[] content)
        => Through(ownerBrain, shareId, door => door.Write(shareId, relativePath, content));

    private async Task<T> Through<T>(string ownerBrain, string shareId, Func<IFileShares, Task<T>> call)
    {
        await Person();
        try { return await call(Door(ownerBrain)); }
        catch (UnauthorizedAccessException)
        {
            await Drop(ownerBrain, shareId);
            throw;
        }
    }

    private async Task Person()
    {
        var (_, brain) = await PersonActs.Require(Context.Caller, Owners, logger);
        if (brain != Id.Brain) { throw PersonActs.Refused(); }
    }

    private IFileShares Door(string ownerBrain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerBrain);
        if (string.Equals(ownerBrain, Id.Brain.Value, StringComparison.Ordinal)) { throw new ArgumentException("That is your own brain.", nameof(ownerBrain)); }
        return SiloNeurons.Get<IFileShares>(services, FileSharesDefaults.Id(ownerBrain));
    }

    private IEnumerable<SharedPointer> Others(string ownerBrain, string shareId)
        => State.Pointers.Where(pointer => pointer.OwnerBrain != ownerBrain || pointer.ShareId != shareId);

    private async Task Drop(string ownerBrain, string shareId)
    {
        var kept = Others(ownerBrain, shareId).ToArray();
        if (kept.Length != State.Pointers.Length) { await Store(new SharedWithMeRecord { Pointers = kept }); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void Warn_publishing_fault(ILogger logger, Exception exception, string operation);
}
