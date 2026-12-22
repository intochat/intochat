using System.Reflection;
using System.Text.Json;

namespace DigitalBrain.Kernel;

internal interface IUntypedSignal
{
    string Alias { get; }

    JsonElement Payload { get; }
}

internal static class SignalAliases
{
    public static string Of(Type signal) => signal.GetCustomAttribute<SignalAttribute>(false)?.Alias ?? signal.Name;

    public static string Of(Signal signal) => signal is IUntypedSignal untyped ? untyped.Alias : Of(signal.GetType());
}
