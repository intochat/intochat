using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.UI.Screens;

public static class ScreenCommands
{
    public static Command Sends<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return new Command(".", SignalAliases.Of(typeof(TSignal)), WithoutNulls(RuntimeProtocol.SerializeToElement(signal, typeof(TSignal))));
    }

    private static JsonElement WithoutNulls(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.EnumerateObject().Any(member => member.Value.ValueKind == JsonValueKind.Null)) { return args; }
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var member in args.EnumerateObject().Where(member => member.Value.ValueKind != JsonValueKind.Null)) { member.WriteTo(writer); }
            writer.WriteEndObject();
        }
        using var stripped = JsonDocument.Parse(buffer.WrittenMemory);
        return stripped.RootElement.Clone();
    }
}
