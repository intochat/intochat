namespace IntoChat.OS.Capabilities.Storage;

public interface IStorageOwnerSource
{
    StorageOwner For(BrainId brain, string origin);
}
