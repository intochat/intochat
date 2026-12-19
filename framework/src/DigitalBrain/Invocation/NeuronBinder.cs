using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DigitalBrain.Kernel;

namespace DigitalBrain.Invocation;

public sealed class NeuronBinder(int? maximumArgumentBytes = null)
{
    public int? MaximumArgumentBytes { get; } = maximumArgumentBytes is { } bound
        ? bound > 0 ? bound : throw new ArgumentOutOfRangeException(nameof(maximumArgumentBytes))
        : null;

    public static ArrangedCall Arrange(Type contract, string method, JsonElement arguments)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (string.IsNullOrWhiteSpace(method)) { throw new BindingException($"{contract.Name}: a method name is required."); }
        var descriptors = CallCatalog.GetOrCreate(contract).Candidates(method);
        if (descriptors.Count == 0) { throw new BindingException($"{contract.Name} has no method {method}."); }
        return Resolve(descriptors, contract, method, arguments);
    }

    public static ArrangedCall Resolve(MethodInfo method, JsonElement arguments)
    {
        ArgumentNullException.ThrowIfNull(method);
        var contract = method.DeclaringType ?? method.ReflectedType ?? typeof(object);
        var candidate = BinderCandidate.Create(method, new NullabilityInfoContext());
        return arguments.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => candidate.MaterializePositional([]),
            JsonValueKind.Array => ArrangePositional(contract, method.Name, [candidate], [.. arguments.EnumerateArray().Select(static e => e.Clone())]),
            JsonValueKind.Object => ArrangeNamed(contract, method.Name, [candidate], arguments),
            _ => throw new BindingException($"{contract.Name}.{method.Name}: arguments must be a JSON object or array, got {arguments.ValueKind}. Expected {candidate.FormatSignature()}."),
        };
    }

    public static object?[] DeserializeArguments(ArrangedCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var parameters = call.Method.GetParameters();
        var values = new object?[parameters.Length];
        for (int index = 0, argument = 0; index < parameters.Length; index++)
        {
            var parameter = parameters[index];
            values[index] = parameter.ParameterType == typeof(CancellationToken)
                ? cancellationToken
                : DeserializeOneArgument(call.Method, parameter, call.Arguments[argument++], argument - 1);
        }
        return values;
    }

    internal CallDescriptor Bind(Type contract, RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (call is null || call.Method is null || call.Arguments is null)
        {
            throw new BindingException($"{contract.Name}: an invocation needs a method and arguments.");
        }
        EnforceArgumentSizeBound(contract, call.Method, call.Arguments);
        var documents = new JsonElement[call.Arguments.Length];
        for (var i = 0; i < call.Arguments.Length; i++)
        {
            if (call.Arguments[i].ValueKind == JsonValueKind.Undefined) { throw new BindingException($"{contract.Name}.{call.Method}: an argument is missing."); }
            documents[i] = call.Arguments[i];
        }
        var method = Arrange(contract, call.Method, ToShape(documents)).Method;
        return CallCatalog.GetOrCreate(contract).Descriptors.First(descriptor => descriptor.Method == method);
    }

    private void EnforceArgumentSizeBound(Type contract, string method, JsonElement[] arguments)
    {
        if (MaximumArgumentBytes is not { } bound) { return; }
        long bytes = 0;
        foreach (var argument in arguments) { bytes += JsonMarshal.GetRawUtf8Value(argument).Length; }
        if (bytes > bound) { throw new BindingException($"{contract.Name}.{method}: arguments of {bytes} bytes exceed the bound of {bound}."); }
    }

    private static object? DeserializeOneArgument(MethodInfo method, ParameterInfo parameter, JsonElement raw, int argIndex)
    {
        object? value;
        try { value = RuntimeProtocol.Deserialize(raw, parameter.ParameterType); }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new BindingException($"Argument {argIndex} of {method.Name}: {error.Message}", error);
        }
        if (value is null && IsNonNullableValueType(parameter.ParameterType))
        {
            throw new BindingException($"{method.DeclaringType?.Name}.{method.Name}: argument {argIndex} cannot be null.");
        }
        return value;
    }

    private static JsonElement ToShape(JsonElement[] arguments)
    {
        if (arguments.Length == 0) { return default; }
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var argument in arguments) { argument.WriteTo(writer); }
            writer.WriteEndArray();
        }
        return JsonElement.Parse(buffer.WrittenSpan);
    }

    private static ArrangedCall Resolve(IReadOnlyList<CallDescriptor> descriptors, Type contract, string method, JsonElement arguments)
    {
        var nullability = new NullabilityInfoContext();
        var candidates = descriptors.Select(d => BinderCandidate.Create(d, nullability)).ToArray();
        return arguments.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => ArrangePositional(contract, method, candidates, []),
            JsonValueKind.Array => ArrangePositional(contract, method, candidates, [.. arguments.EnumerateArray().Select(static e => e.Clone())]),
            JsonValueKind.Object => ArrangeNamed(contract, method, candidates, arguments),
            _ => throw new BindingException($"{contract.Name}.{method}: arguments must be a JSON object or array, got {arguments.ValueKind}. Expected {FormatOverloads(candidates)}."),
        };
    }

    private static ArrangedCall ArrangePositional(Type contract, string method, BinderCandidate[] candidates, JsonElement[] provided)
    {
        var exact = candidates.Where(c => c.Parameters.Length == provided.Length).ToArray();
        var compatible = exact.Length > 0 ? exact : candidates.Where(c => c.AcceptsPositionalCount(provided.Length)).ToArray();
        if (compatible.Length == 0)
        {
            throw new BindingException($"{contract.Name} has no method {method} taking {provided.Length} arguments. Expected {FormatOverloads(candidates)}.");
        }
        if (compatible.Length == 1) { return compatible[0].MaterializePositional(provided); }
        return DisambiguateOverloads(contract, method, compatible.Select(c => (c, c.MaterializePositional(provided))).ToArray(), compatible);
    }

    private static ArrangedCall ArrangeNamed(Type contract, string method, BinderCandidate[] candidates, JsonElement arguments)
    {
        var given = ReadNamedArguments(contract, method, arguments);
        var evaluations = candidates.Select(c => c.EvaluateNamed(given)).ToArray();
        var qualifying = evaluations.Where(static e => e.Qualifies).ToArray();
        if (qualifying.Length == 0) { throw CreateNamedFailure(contract, method, candidates, given, evaluations); }
        if (qualifying.Length == 1) { return qualifying[0].Materialize(); }
        var exact = qualifying.Where(e => e.Candidate.Parameters.Length == given.Count).ToArray();
        if (exact.Length == 1) { return exact[0].Materialize(); }
        if (exact.Length > 1) { qualifying = exact; }
        return DisambiguateOverloads(contract, method, qualifying.Select(e => (e.Candidate, e.Materialize())).ToArray(), qualifying.Select(static q => q.Candidate));
    }

    private static List<(string Name, string Normalized, JsonElement Value)> ReadNamedArguments(Type contract, string method, JsonElement arguments)
    {
        var given = new List<(string Name, string Normalized, JsonElement Value)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
        {
            var normalized = NormalizeName(property.Name);
            if (!seen.Add(normalized)) { throw new BindingException($"{contract.Name}.{method}: duplicate argument '{property.Name}'."); }
            given.Add((property.Name, normalized, property.Value.Clone()));
        }
        return given;
    }

    private static ArrangedCall DisambiguateOverloads(
        Type contract, string method, (BinderCandidate Candidate, ArrangedCall Call)[] arranged, IEnumerable<BinderCandidate> fallbackOverloads)
    {
        var matching = arranged.Where(item => Accepts(item.Candidate.Descriptor, item.Call.Arguments)).ToArray();
        if (matching.Length > 1)
        {
            var bestScore = matching.Max(item => Specificity(item.Candidate.Descriptor));
            matching = matching.Where(item => Specificity(item.Candidate.Descriptor) == bestScore).ToArray();
        }
        return matching.Length switch
        {
            1 => matching[0].Call,
            0 => throw new BindingException($"{contract.Name}.{method}: the arguments match no overload ({FormatOverloads(fallbackOverloads)})."),
            _ => throw new BindingException($"{contract.Name}.{method}: the arguments match more than one overload ({FormatOverloads(matching.Select(static m => m.Candidate))})."),
        };
    }

    private static BindingException CreateNamedFailure(
        Type contract, string method, BinderCandidate[] candidates, List<(string Name, string Normalized, JsonElement Value)> given, NamedEvaluation[] evaluations)
    {
        if (evaluations.Length == 1) { return SingleOverloadFailure(contract, method, evaluations[0]); }
        var overloads = FormatOverloads(candidates);
        var unknownToAll = given.Where(g => candidates.All(c => !c.HasParameter(g.Name, g.Normalized))).Select(static g => g.Name).ToArray();
        if (unknownToAll.Length > 0) { return new BindingException($"{contract.Name}.{method}: unknown argument {FormatQuoted(unknownToAll)}. Expected {overloads}."); }
        var validNames = evaluations.Where(static e => e.Unknown.Count == 0).ToArray();
        if (validNames.Length == 1 && validNames[0].Missing.Count > 0)
        {
            return new BindingException($"{contract.Name}.{method}: missing {FormatQuoted(validNames[0].Missing)} ({overloads}).");
        }
        var commonMissing = evaluations[0].Missing.Where(name => evaluations.All(e => e.Missing.Contains(name, StringComparer.Ordinal))).ToArray();
        return commonMissing.Length > 0
            ? new BindingException($"{contract.Name}.{method}: missing {FormatQuoted(commonMissing)} ({overloads}).")
            : new BindingException($"{contract.Name}.{method}: the arguments match no overload ({overloads}).");
    }

    private static BindingException SingleOverloadFailure(Type contract, string method, NamedEvaluation only)
    {
        var signature = only.Candidate.FormatSignature();
        if (only.Unknown.Count > 0 && only.Missing.Count > 0)
        {
            return new BindingException($"{contract.Name}.{method}: unknown argument {FormatQuoted(only.Unknown)}, missing {FormatQuoted(only.Missing)} ({signature}).");
        }
        return only.Unknown.Count > 0
            ? new BindingException($"{contract.Name}.{method}: unknown argument {FormatQuoted(only.Unknown)} ({signature}).")
            : new BindingException($"{contract.Name}.{method}: missing {FormatQuoted(only.Missing)} ({signature}).");
    }

    private static bool Accepts(CallDescriptor candidate, JsonElement[] arguments)
    {
        var argument = 0;
        foreach (var type in candidate.ParameterTypes)
        {
            if (type == typeof(CancellationToken)) { continue; }
            try { _ = RuntimeProtocol.Deserialize(arguments[argument++], type); }
            catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException) { return false; }
        }
        return true;
    }

    private static int Specificity(CallDescriptor candidate)
        => candidate.ParameterTypes.Count(static type => type != typeof(CancellationToken) && type != typeof(JsonElement) && type != typeof(object));

    internal static string NormalizeName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name) { if (ch != '_') { builder.Append(char.ToLowerInvariant(ch)); } }
        return builder.ToString();
    }

    private static string FormatOverloads(IEnumerable<BinderCandidate> candidates) => string.Join(" or ", candidates.Select(static c => c.FormatSignature()));
    private static string FormatQuoted(IEnumerable<string> names) => string.Join(", ", names.Select(static n => $"'{n}'"));

    internal static JsonElement SerializeDefault(ParameterInfo parameter)
    {
        if (!parameter.HasDefaultValue) { return RuntimeProtocol.SerializeToElement(null, parameter.ParameterType); }
        var value = parameter.DefaultValue is DBNull ? null : parameter.DefaultValue;
        var targetType = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (value is not null && targetType.IsEnum && value.GetType() != targetType) { value = Enum.ToObject(targetType, value); }
        return RuntimeProtocol.SerializeToElement(value, parameter.ParameterType);
    }

    internal static bool IsNonNullableValueType(Type type)
        => type.IsValueType && Nullable.GetUnderlyingType(type) is null;

    internal static JsonElement NormalizeElement(ParameterInfo parameter, JsonElement element)
        => element.ValueKind == JsonValueKind.Null && parameter.HasDefaultValue && IsNonNullableValueType(parameter.ParameterType)
            ? SerializeDefault(parameter)
            : element;
}
