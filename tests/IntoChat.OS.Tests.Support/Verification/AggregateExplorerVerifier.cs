using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

internal sealed record CandidateInvocation(MethodInfo Method, object?[] Args, string Label);

internal static class AggregateExplorerVerifier<TState> where TState : class
{
    public static void CheckInvariants(StateGraphState<TState> current, MemberInfo[] invariants, List<ExplorerViolation> violations)
    {
        foreach (var member in invariants)
        {
            var attr = member.GetCustomAttribute<InvariantAttribute>(inherit: true)!;
            if (!TryEvaluateInvariant(current, member, violations, out var value)) { continue; }
            if (value is bool ok && !ok)
            {
                violations.Add(new ExplorerViolation(current.Id, current.Label, "Invariant", member.Name, attr.Message ?? $"Invariant '{member.Name}' evaluated to false."));
            }
            else if (value is Rule { Broken: true } brokenRule)
            {
                violations.Add(new ExplorerViolation(current.Id, current.Label, "Invariant", brokenRule.Name, brokenRule.Message));
            }
        }
    }

    public static void VerifyRender(StateGraphState<TState> current, Func<TState, Node>? render, List<ExplorerViolation> violations)
    {
        if (render is null) { return; }
        if (!TryBuildWireView(current, render, violations, out var wire)) { return; }
        InspectWireTree(wire, current, new HashSet<string>(StringComparer.Ordinal), violations);
    }

    private static bool TryEvaluateInvariant(StateGraphState<TState> current, MemberInfo member, List<ExplorerViolation> violations, out object? value)
    {
        try
        {
            value = member switch
            {
                PropertyInfo prop => prop.GetValue(current.State),
                MethodInfo method when method.GetParameters().Length == 0 => method.Invoke(current.State, null),
                _ => null,
            };
            return true;
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            violations.Add(new ExplorerViolation(current.Id, current.Label, "Invariant", member.Name, tie.InnerException.Message));
            value = null;
            return false;
        }
    }

    private static bool TryBuildWireView(StateGraphState<TState> current, Func<TState, Node> render, List<ExplorerViolation> violations, out JsonElement wire)
    {
        Node root;
        try { root = render(current.State); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning("AggregateExplorer render failed for screen '{0}': {1}", current.Id, ex);
            violations.Add(new ExplorerViolation(current.Id, current.Label, "RenderException", "Render", $"{ex.GetType().Name}: {ex.Message}"));
            wire = default;
            return false;
        }

        try
        {
            wire = RuntimeProtocol.SerializeToElement(new View("Explorer", Kit.BindOwner(root, "explorer")), typeof(View));
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceWarning("AggregateExplorer wire serialization failed for screen '{0}': {1}", current.Id, ex);
            violations.Add(new ExplorerViolation(current.Id, current.Label, "WireSerialization", "View", $"{ex.GetType().Name}: {ex.Message}"));
            wire = default;
            return false;
        }
    }

    private static void InspectWireTree(JsonElement element, StateGraphState<TState> current, HashSet<string> seenKeys, List<ExplorerViolation> violations)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            CheckDuplicateKey(element, current, seenKeys, violations);
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Name is not ("command" or "close" or "onSubmit" or "args")) { InspectWireTree(prop.Value, current, seenKeys, violations); }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) { InspectWireTree(item, current, seenKeys, violations); }
        }
    }

    private static void CheckDuplicateKey(JsonElement element, StateGraphState<TState> current, HashSet<string> seenKeys, List<ExplorerViolation> violations)
    {
        if (element.TryGetProperty("key", out var keyProp)
            && keyProp.ValueKind == JsonValueKind.String
            && keyProp.GetString() is { Length: > 0 } key
            && IsAddressableNode(element)
            && !seenKeys.Add(key))
        {
            violations.Add(new ExplorerViolation(current.Id, current.Label, "DuplicateKey", key, $"Interactive node key '{key}' appears more than once in Render({current.Label})."));
        }
    }

    private static bool IsAddressableNode(JsonElement obj)
        => (obj.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String)
            || (obj.TryGetProperty("command", out var c) && c.ValueKind == JsonValueKind.Object)
            || (obj.TryGetProperty("close", out var cl) && cl.ValueKind == JsonValueKind.Object)
            || (obj.TryGetProperty("intent", out var i) && i.ValueKind == JsonValueKind.Object)
            || (obj.TryGetProperty("resolve", out var r) && r.ValueKind == JsonValueKind.Object)
            || (obj.TryGetProperty("onSubmit", out var s) && s.ValueKind == JsonValueKind.Object);

    public static List<CandidateInvocation> BuildCandidateInvocations(MethodInfo[] methods, ChoiceSet choices)
    {
        var list = new List<CandidateInvocation>();
        var seenLabels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in methods) { AddMethodInvocations(method, choices, list, seenLabels); }
        return list;
    }

    private static void AddMethodInvocations(MethodInfo method, ChoiceSet choices, List<CandidateInvocation> list, HashSet<string> seenLabels)
    {
        var parameters = method.GetParameters();
        if (parameters.Length == 0)
        {
            var label = FormatInvocation(method.Name, []);
            if (seenLabels.Add(label)) { list.Add(new CandidateInvocation(method, [], label)); }
            return;
        }

        var perParam = parameters.Select(IReadOnlyList<object?> (p) => p.ParameterType == typeof(CancellationToken) ? [CancellationToken.None] : choices.ValuesFor(p)).ToArray();
        foreach (var combo in CartesianProduct(perParam))
        {
            var label = FormatInvocation(method.Name, combo);
            if (seenLabels.Add(label)) { list.Add(new CandidateInvocation(method, combo, label)); }
        }
    }

    private static IEnumerable<object?[]> CartesianProduct(IReadOnlyList<object?>[] sequences)
    {
        if (sequences.Length == 0) { yield return []; yield break; }
        var indices = new int[sequences.Length];
        do
        {
            var current = new object?[sequences.Length];
            for (var i = 0; i < sequences.Length; i++) { current[i] = sequences[i][indices[i]]; }
            yield return current;
        }
        while (AdvanceIndices(sequences, indices));
    }

    private static bool AdvanceIndices(IReadOnlyList<object?>[] sequences, int[] indices)
    {
        for (var pos = sequences.Length - 1; pos >= 0; pos--) { if (++indices[pos] < sequences[pos].Count) { return true; } indices[pos] = 0; }
        return false;
    }

    private static string FormatInvocation(string methodName, object?[] args)
        => args.Length == 0 ? $"{methodName}()" : $"{methodName}({string.Join(", ", args.Where(static a => a is not CancellationToken).Select(FormatArgLiteral))})";

    private static string FormatArgLiteral(object? arg) => arg switch
    {
        null => "null",
        string s => $"\"{s}\"",
        bool b => b ? "true" : "false",
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => arg.ToString() ?? "?",
    };
}
