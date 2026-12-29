using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Theme;

public static class Space
{
    public const double Xxs = DesignTokenSpace.S2;
    public const double Xs = DesignTokenSpace.S4;
    public const double S6 = DesignTokenSpace.S6;
    public const double Sm = DesignTokenSpace.S8;
    public const double S10 = DesignTokenSpace.S10;
    public const double Md = DesignTokenSpace.S12;
    public const double S14 = DesignTokenSpace.S14;
    public const double Lg = DesignTokenSpace.S16;
    public const double S18 = DesignTokenSpace.S18;
    public const double S20 = DesignTokenSpace.S20;
    public const double Xl = DesignTokenSpace.S24;
    public const double S28 = DesignTokenSpace.S28;
    public const double Xxl = DesignTokenSpace.S32;
    public const double Xxxl = DesignTokenSpace.S48;
}

[JsonConverter(typeof(JsonStringEnumConverter<ControlSize>))]
public enum ControlSize
{
    Sm = 0,
    Md = 1,
    Lg = 2,
}
