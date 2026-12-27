using System.Text.Json;
using Orleans;
using Orleans.Serialization.Cloning;

namespace IntoChat.Sdk.UI;

public sealed record View(string Title, Node Root)
{
    public const string ActRoute = "act";
}

[GenerateSerializer]
public sealed record ViewRef(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Name);

[GenerateSerializer, Alias("ui.view")]
public struct ViewSurrogate
{
    [Id(0)] public byte[]? Utf8;
}

[RegisterCopier]
public sealed class ViewCopier : IDeepCopier<View>
{
    public View? DeepCopy(View? input, CopyContext context) => input;
}

[RegisterConverter]
public sealed class ViewSurrogateConverter : IConverter<View, ViewSurrogate>
{
    public View ConvertFromSurrogate(in ViewSurrogate surrogate)
        => surrogate.Utf8 is null or { Length: 0 }
            ? null!
            : JsonSerializer.Deserialize(surrogate.Utf8, UiCoreJsonContext.Default.View)!;

    public ViewSurrogate ConvertToSurrogate(in View value)
        => new() { Utf8 = value is null ? null : JsonSerializer.SerializeToUtf8Bytes(value, UiCoreJsonContext.Default.View) };
}
