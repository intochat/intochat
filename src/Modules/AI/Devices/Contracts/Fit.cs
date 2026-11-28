using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<Fit>))]
public enum Fit
{
    Good,
    Slow,
    WontFit,
}
