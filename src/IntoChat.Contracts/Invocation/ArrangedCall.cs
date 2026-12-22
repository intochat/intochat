using System.Reflection;
using System.Text.Json;

namespace IntoChat.Invocation;

public sealed record ArrangedCall(MethodInfo Method, JsonElement[] Arguments);
