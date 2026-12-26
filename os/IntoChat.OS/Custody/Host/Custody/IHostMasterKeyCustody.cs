using IntoChat.Sdk.Sandbox.Hosting;
namespace IntoChat.Host.Custody;

public interface IHostMasterKeyCustody : IMasterKeyCustody
{
    MasterKeyCustodyKind Kind { get; }
}
