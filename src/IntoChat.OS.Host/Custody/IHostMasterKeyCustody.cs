namespace IntoChat.OS.Host.Custody;

public interface IHostMasterKeyCustody : IMasterKeyCustody
{
    MasterKeyCustodyKind Kind { get; }
}
