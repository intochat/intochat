using System.Reflection;
using System.Text.Json;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Invocation;

internal sealed class ParameterSlot(ParameterInfo info, string name, string normalized, bool isOptional)
{
    public ParameterInfo Info { get; } = info;
    public string Name { get; } = name;
    public string Normalized { get; } = normalized;
    public bool IsOptional { get; } = isOptional;
}

internal sealed class BinderCandidate(CallDescriptor descriptor, ParameterSlot[] parameters)
{
    public CallDescriptor Descriptor { get; } = descriptor;
    public ParameterSlot[] Parameters { get; } = parameters;

    public static BinderCandidate Create(CallDescriptor descriptor, NullabilityInfoContext nullability)
        => new(descriptor, Slots(descriptor.Method, nullability));

    public static BinderCandidate Create(MethodInfo method, NullabilityInfoContext nullability)
        => new(new CallDescriptor(method.Name, method.GetParameters().Count(static p => p.ParameterType != typeof(CancellationToken)), method.ReturnType, Invoker: null!)
        {
            Contract = method.DeclaringType ?? method.ReflectedType ?? typeof(object),
            Method = method,
            ParameterTypes = [.. method.GetParameters().Select(static p => p.ParameterType)],
        }, Slots(method, nullability));

    private static ParameterSlot[] Slots(MethodInfo method, NullabilityInfoContext nullability)
    {
        var rawParameters = method.GetParameters();
        var slots = new List<ParameterSlot>(rawParameters.Length);
        foreach (var p in rawParameters)
        {
            if (p.ParameterType == typeof(CancellationToken)) { continue; }
            var name = p.Name ?? $"arg{slots.Count}";
            var nullable = Nullable.GetUnderlyingType(p.ParameterType) is not null
                || (!p.ParameterType.IsValueType && nullability.Create(p).ReadState == NullabilityState.Nullable);
            slots.Add(new ParameterSlot(p, name, NeuronBinder.NormalizeName(name), p.HasDefaultValue || nullable));
        }
        return [.. slots];
    }

    public bool AcceptsPositionalCount(int count)
    {
        if (count > Parameters.Length) { return false; }
        for (var i = count; i < Parameters.Length; i++)
        {
            if (!Parameters[i].Info.HasDefaultValue) { return false; }
        }
        return true;
    }

    public ArrangedCall MaterializePositional(JsonElement[] provided)
    {
        var result = new JsonElement[Parameters.Length];
        for (var i = 0; i < Parameters.Length; i++)
        {
            result[i] = i < provided.Length
                ? NeuronBinder.NormalizeElement(Parameters[i].Info, provided[i])
                : NeuronBinder.SerializeDefault(Parameters[i].Info);
        }
        return new ArrangedCall(Descriptor.Method, result);
    }

    public bool HasParameter(string name, string normalized) => FindParameter(name, normalized) >= 0;

    public NamedEvaluation EvaluateNamed(List<(string Name, string Normalized, JsonElement Value)> given)
    {
        var bound = new JsonElement?[Parameters.Length];
        var unknown = new List<string>();
        foreach (var (name, normalized, value) in given)
        {
            var index = FindParameter(name, normalized);
            if (index < 0) { unknown.Add(name); }
            else { bound[index] = value; }
        }
        var missing = new List<string>();
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (bound[i] is null && !Parameters[i].IsOptional) { missing.Add(Parameters[i].Name); }
        }
        return new NamedEvaluation(this, bound, unknown, missing);
    }

    public string FormatSignature()
    {
        if (Parameters.Length == 0) { return $"{Descriptor.MethodName}()"; }
        var firstOptional = FindFirstTrailingOptional();
        if (firstOptional >= -1)
        {
            if (firstOptional < 0) { return $"{Descriptor.MethodName}({string.Join(", ", Parameters.Select(static p => p.Name))})"; }
            var optionalText = string.Join(", ", Parameters[firstOptional..].Select(static p => p.Name));
            return firstOptional == 0
                ? $"{Descriptor.MethodName}([{optionalText}])"
                : $"{Descriptor.MethodName}({string.Join(", ", Parameters[..firstOptional].Select(static p => p.Name))}[, {optionalText}])";
        }
        return $"{Descriptor.MethodName}({string.Join(", ", Parameters.Select(static p => p.IsOptional ? $"[{p.Name}]" : p.Name))})";
    }

    private int FindFirstTrailingOptional()
    {
        var firstOptional = -1;
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (Parameters[i].IsOptional) { if (firstOptional < 0) { firstOptional = i; } }
            else if (firstOptional >= 0) { return -2; }
        }
        return firstOptional;
    }

    private int FindParameter(string name, string normalized)
    {
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (string.Equals(Parameters[i].Name, name, StringComparison.OrdinalIgnoreCase)) { return i; }
        }
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (string.Equals(Parameters[i].Normalized, normalized, StringComparison.Ordinal)) { return i; }
        }
        return -1;
    }
}

internal sealed class NamedEvaluation(BinderCandidate candidate, JsonElement?[] bound, List<string> unknown, List<string> missing)
{
    public BinderCandidate Candidate { get; } = candidate;
    public List<string> Unknown { get; } = unknown;
    public List<string> Missing { get; } = missing;
    public bool Qualifies => Unknown.Count == 0 && Missing.Count == 0;

    public ArrangedCall Materialize()
    {
        var result = new JsonElement[Candidate.Parameters.Length];
        for (var i = 0; i < Candidate.Parameters.Length; i++)
        {
            result[i] = bound[i] is { } value
                ? NeuronBinder.NormalizeElement(Candidate.Parameters[i].Info, value)
                : NeuronBinder.SerializeDefault(Candidate.Parameters[i].Info);
        }
        return new ArrangedCall(Candidate.Descriptor.Method, result);
    }
}
