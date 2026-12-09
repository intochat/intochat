namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The small formatting port every visible timestamp uses. It renders the resolved appearance's date
/// format, time zone and language; it never reads a second source.
/// </summary>
public interface IUiFormat
{
    string Date(DateTimeOffset value);

    string Time(DateTimeOffset value);

    string TimeZoneLabel { get; }
}
