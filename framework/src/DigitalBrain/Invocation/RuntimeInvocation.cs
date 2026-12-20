using System.Text.Json;

namespace DigitalBrain.Invocation;

public sealed record RuntimeInvocation(string Behavior, string Contract, string Key, string Method, JsonElement[] Arguments)
{
    public bool? DeclaredInterleaved { get; init; }
}
