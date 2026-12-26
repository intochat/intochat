namespace IntoChat.Sdk.Settings;

public interface IUiFormat
{
    string Date(DateTimeOffset value);

    string Time(DateTimeOffset value);

    string TimeZoneLabel { get; }
}
