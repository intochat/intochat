using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Cloud.Link;

[NeuronAlias("devices.link"), DefaultNeuronType("devices.link")]
public interface IDeviceLink
{
    static string Key(string brain) => $"{brain}/device-link";

    Task<LinkStatus> Join(Uri server, Code code);
    Task<LinkStatus> Status();
    Task<LinkStatus> SetAllowClientCodeSandbox(bool allow);
    Task<LinkStatus> SetAllowWindowsFolderGateway(bool allow) => Status();
    Task<LinkStatus> SetAllowConsole(bool allow) => Status();
    Task<LinkStatus> SetAllowConnectedEngineering(bool allow) => Status();
    Task Leave();
}
