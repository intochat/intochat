using System.Reflection;

namespace IntoChat.Kernel;

internal static class SignalAliases
{
    public static string Of(Type signal) => signal.GetCustomAttribute<SignalAttribute>(false)?.Alias ?? signal.Name;

    public static string Of(Signal signal) => Of(signal.GetType());
}
