using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody;

public interface IHostMasterKeyCustody : IMasterKeyCustody
{
    MasterKeyCustodyKind Kind { get; }
}
