using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.UI;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Command))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(View))]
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
