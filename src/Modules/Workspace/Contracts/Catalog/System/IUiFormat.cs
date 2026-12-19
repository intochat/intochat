namespace IntoChat.OS.Modules.Apps;

public interface IUiFormat
{
    string Date(DateTimeOffset value);

    string Time(DateTimeOffset value);

    string TimeZoneLabel { get; }
}
