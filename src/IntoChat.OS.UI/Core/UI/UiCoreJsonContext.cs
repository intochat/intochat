using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Invocation;
using DigitalBrain.Units;

namespace DigitalBrain.UI;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UiStyle))]
[JsonSerializable(typeof(UiStyleBuilder))]
[JsonSerializable(typeof(Command))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(View))]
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
