using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Theme;

public static class Space
{
    public const double Xxs = 2;
    public const double Xs = 4;
    public const double S6 = 6;
    public const double Sm = 8;
    public const double S10 = 10;
    public const double Md = 12;
    public const double S14 = 14;
    public const double Lg = 16;
    public const double S18 = 18;
    public const double S20 = 20;
    public const double Xl = 24;
    public const double S28 = 28;
    public const double Xxl = 32;
    public const double Xxxl = 48;
}

[JsonConverter(typeof(JsonStringEnumConverter<ControlSize>))]
public enum ControlSize
{
    Sm = 0,
    Md = 1,
    Lg = 2,
}
