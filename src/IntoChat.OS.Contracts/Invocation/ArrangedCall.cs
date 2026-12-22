using System.Reflection;
using System.Text.Json;

namespace IntoChat.OS.Invocation;

public sealed record ArrangedCall(MethodInfo Method, JsonElement[] Arguments);
