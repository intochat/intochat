namespace DigitalBrain.Capabilities.Storage;

public interface IStorageOwnerSource
{
    StorageOwner For(BrainId brain, string origin);
}
