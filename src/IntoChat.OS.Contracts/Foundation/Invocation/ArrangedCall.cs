using System.Reflection;
using System.Text.Json;

namespace DigitalBrain.Invocation;

public sealed record ArrangedCall(MethodInfo Method, JsonElement[] Arguments);
