namespace IntoChat.Host.Custody;

public interface IHostMasterKeyCustody : IMasterKeyCustody
{
    MasterKeyCustodyKind Kind { get; }
}
