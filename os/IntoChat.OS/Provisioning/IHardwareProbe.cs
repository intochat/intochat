using IntoChat.Sdk.AI;
namespace IntoChat.Host.Devices;

public interface IHardwareProbe
{
    Hardware Read();
}
