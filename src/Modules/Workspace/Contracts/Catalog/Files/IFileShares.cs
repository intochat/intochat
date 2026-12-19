using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

public enum ShareRole
{
    Viewer = 0,
    Editor = 1,
}

public sealed record WorkspaceShare(string Id, string Account, string Path, bool IsFolder, ShareRole Role, DateTimeOffset SharedAt, bool Broken = false);

public sealed record SharedEntry(string Path, string Name, bool IsFolder, long? Size, DateTimeOffset? Modified, string ModifiedBy);

[DigitalBrain.Signal("files.share.served")]
public sealed record FileShareServed(string ShareId, string Account, string Path, bool Write) : DigitalBrain.Signal;

[DigitalBrain.Signal("files.shares.changed")]
public sealed record FileSharesChanged(int Count) : DigitalBrain.Signal;

public static class FileSharesDefaults
{
    public const string TypeName = "files.shares";
    public const string KeyPart = "files/shares";
    public static DigitalBrain.NeuronId Id(string ownerBrain) => new(new DigitalBrain.BrainId(ownerBrain), TypeName, KeyPart);
}

[Shareable, Offered, NeuronAlias(FileSharesDefaults.TypeName), DefaultNeuronType(FileSharesDefaults.TypeName)]
public interface IFileShares
{
    Task<WorkspaceShare> Share(string account, string path, ShareRole role);
    Task Unshare(string shareId);
    [ReadOnlyCall] Task<WorkspaceShare[]> Shares();

    [Shared, ReadOnlyCall] Task<WorkspaceShare[]> SharedWithCaller();
    [Shared, ReadOnlyCall] Task<WorkspaceShare> Describe(string shareId);
    [Shared, ReadOnlyCall] Task<SharedEntry[]> List(string shareId, string? relativePath);
    [Shared, ReadOnlyCall] Task<byte[]?> Read(string shareId, string? relativePath);
    [Shared] Task<SharedEntry> Write(string shareId, string relativePath, byte[] content);
}

public sealed record SharedPointer(string OwnerBrain, string OwnerAccount, string ShareId, string Path, bool IsFolder, ShareRole Role);

public static class SharedWithMeDefaults
{
    public const string TypeName = "files.shared-with-me";
    public const string KeyPart = "files/shared-with-me";
    public static string Key(string brain) => $"{brain}/{KeyPart}";
    public static DigitalBrain.NeuronId Id(string brain) => new(new DigitalBrain.BrainId(brain), TypeName, KeyPart);
}

[NeuronAlias(SharedWithMeDefaults.TypeName), DefaultNeuronType(SharedWithMeDefaults.TypeName)]
public interface ISharedWithMe
{
    Task<SharedPointer[]> Refresh();

    Task<SharedPointer> Add(string ownerBrain, string shareId);
    Task Forget(string ownerBrain, string shareId);
    [ReadOnlyCall] Task<SharedPointer[]> Pointers();
    Task<SharedEntry[]> List(string ownerBrain, string shareId, string? relativePath);
    Task<byte[]?> Read(string ownerBrain, string shareId, string? relativePath);
    Task<SharedEntry> Write(string ownerBrain, string shareId, string relativePath, byte[] content);
}

public interface IBrainOwners
{
    Task<string?> OwnerAccount(DigitalBrain.BrainId brain, CancellationToken cancellationToken = default);

    async Task<(string Principal, string Account)?> OwnerIdentity(DigitalBrain.BrainId brain, CancellationToken cancellationToken = default)
        => await OwnerAccount(brain, cancellationToken).ConfigureAwait(false) is { Length: > 0 } account
            ? (account, account)
            : null;
}
