namespace IntoChat.Host.Devices;

public interface IHardwareProbe
{
    Hardware Read();

    void ReportNpu();
}
