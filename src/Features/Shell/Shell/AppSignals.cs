using System.Buffers;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps;

public static class AppSignals
{
    public static Intent Copy(string text) => new(IntentKind.Copy, text);

    public static Intent Open(string target) => new(IntentKind.OpenWindow, target);

    public static Intent OpenApp(string app, string? input = null)
        => Open($"os://window/open?app={app}" + (string.IsNullOrEmpty(input) ? "" : $"&input={Uri.EscapeDataString(input)}"));

    public static Intent OpenApp<TArgs>(
        string app,
        TArgs args,
        string transition = ViewTransition.FadeThrough,
        string? fromNeuron = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        var json = args is null
            ? "{}"
            : StripNullProperties(RuntimeProtocol.SerializeToElement(args, typeof(TArgs))).GetRawText();
        var normalizedTransition = string.IsNullOrWhiteSpace(transition)
            ? ViewTransition.FadeThrough
            : ViewTransition.Normalize(transition);
        var uri = $"os://window/open?app={app}&args={Uri.EscapeDataString(json)}&transition={Uri.EscapeDataString(normalizedTransition)}";
        if (!string.IsNullOrWhiteSpace(fromNeuron))
        {
            uri += $"&from={Uri.EscapeDataString(fromNeuron.Trim())}";
        }

        return Open(uri);
    }

    private static JsonElement StripNullProperties(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !HasNullProperty(element))
        {
            return element;
        }

        var buffer = new ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Null)
                {
                    prop.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        using var doc = JsonDocument.Parse(buffer.WrittenMemory);
        return doc.RootElement.Clone();
    }

    private static bool HasNullProperty(JsonElement element)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                return true;
            }
        }

        return false;
    }
}
