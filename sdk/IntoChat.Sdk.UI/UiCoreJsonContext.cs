using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;

namespace IntoChat.Sdk.UI;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Command))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(View))]
[JsonSerializable(typeof(WindowSpec))]
[JsonSerializable(typeof(WindowRole))]
[JsonSerializable(typeof(WindowPlacement))]
[JsonSerializable(typeof(Clicked))]
[JsonSerializable(typeof(Toggled))]
[JsonSerializable(typeof(ValueChanged))]
[JsonSerializable(typeof(Submitted))]
[JsonSerializable(typeof(Selected))]
[JsonSerializable(typeof(Hovered))]
internal sealed partial class UiCoreJsonContext : JsonSerializerContext;

internal static class UiCoreModuleInitializer
{
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Registers UI wire JSON metadata with RuntimeProtocol on assembly load.")]
    [ModuleInitializer]
    internal static void Initialize()
    {
        RuntimeProtocol.Register(UiCoreJsonContext.Default);
    }
}
