
namespace IntoChat.OS.Host.Devices;

public interface IHardwareProbe
{
    Hardware Read();

    void ReportNpu();
}
