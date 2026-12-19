using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.UI;

namespace DigitalBrain;

public static class ScreenCommands
{
    public static Command Sends<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return new Command(".", SignalAliases.Of(typeof(TSignal)), WithoutNulls(PooledJson.Encode(signal, typeof(TSignal))));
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
