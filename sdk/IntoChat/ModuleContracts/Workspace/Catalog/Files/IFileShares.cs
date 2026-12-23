using IntoChat.Access;
using IntoChat.Components;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps;

public enum ShareRole
{
    Viewer = 0,
    Editor = 1,
}

public sealed record WorkspaceShare(string Id, string Account, string Path, bool IsFolder, ShareRole Role, DateTimeOffset SharedAt, bool Broken = false);

public sealed record SharedEntry(string Path, string Name, bool IsFolder, long? Size, DateTimeOffset? Modified, string ModifiedBy);

[IntoChat.Signal("files.share.served")]
public sealed record FileShareServed(string ShareId, string Account, string Path, bool Write) : DigitalBrain.Signal;

[IntoChat.Signal("files.shares.changed")]
public sealed record FileSharesChanged(int Count) : DigitalBrain.Signal;

public static class FileSharesDefaults
{
    public const string TypeName = "files.shares";
    public const string KeyPart = "files/shares";
    public static DigitalBrain.NeuronId Id(string ownerBrain) => new(new DigitalBrain.BrainId(ownerBrain), TypeName, KeyPart);
}

[Shareable, NeuronAlias(FileSharesDefaults.TypeName), DefaultNeuronType(FileSharesDefaults.TypeName)]
public interface IFileShares
{
    Task<WorkspaceShare> Share(string account, string path, ShareRole role);
    Task Unshare(string shareId);
    [Orleans.Concurrency.ReadOnly] Task<WorkspaceShare[]> Shares();

    [Shared, Orleans.Concurrency.ReadOnly] Task<WorkspaceShare[]> SharedWithCaller();
    [Shared, Orleans.Concurrency.ReadOnly] Task<WorkspaceShare> Describe(string shareId);
    [Shared, Orleans.Concurrency.ReadOnly] Task<SharedEntry[]> List(string shareId, string? relativePath);
    [Shared, Orleans.Concurrency.ReadOnly] Task<byte[]?> Read(string shareId, string? relativePath);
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
    [Orleans.Concurrency.ReadOnly] Task<SharedPointer[]> Pointers();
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
