using System.Text.Json;

namespace IntoChat.OS.Invocation;

public sealed record RuntimeInvocation(string Behavior, string Contract, string Key, string Method, JsonElement[] Arguments)
{
    public bool? DeclaredInterleaved { get; init; }
}
