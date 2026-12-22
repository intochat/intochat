using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using Reqnroll;

namespace IntoChat.SkillVerifier.Testing.Bdd;

internal static partial class BddBindingInvoker
{
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "BDD step binding methods are preserved by AotPreservationGenerator.")]
    internal static BindingCatalog DiscoverBindingMetadata(IEnumerable<Type> bindingTypes)
    {
        var steps = new List<StepBinding>();
        var beforeHooks = new List<HookBinding>();
        var afterHooks = new List<HookBinding>();

        foreach (var type in bindingTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                CollectMethodBindings(type, method, steps, beforeHooks, afterHooks);
            }
        }

        beforeHooks.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        afterHooks.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        return new BindingCatalog(steps, beforeHooks, afterHooks);
    }

    internal static Regex CompilePattern(string pattern)
    {
        var normalized = CucumberPlaceholderRegex().Replace(pattern, static match => match.Value switch
        {
            "{string}" => "\"([^\"]*)\"",
            "{int}" => @"(-?\d+)",
            "{float}" => @"(-?\d+(?:\.\d+)?)",
            "{word}" => @"(\S+)",
            _ => match.Value,
        });

        var anchored = normalized.StartsWith('^') && normalized.EndsWith('$')
            ? normalized
            : $"^(?:{normalized})$";
        return new Regex(anchored, RegexOptions.CultureInvariant);
    }

    internal static async Task InvokeHookAsync(HookBinding hook, TestOsBddContext context, Dictionary<Type, object> instances)
    {
        var instance = hook.Method.IsStatic ? null : ResolveBindingInstance(hook.DeclaringType, context, instances);
        var parameters = hook.Method.GetParameters();
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            args[i] = ResolveHookParameter(hook, parameters[i], context);
        }

        await InvokeMethodAsync(instance, hook.Method, args).ConfigureAwait(false);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "BDD step binding classes and constructors are preserved by AotPreservationGenerator.")]
    internal static object ResolveBindingInstance(Type bindingType, TestOsBddContext context, Dictionary<Type, object> instances)
    {
        if (instances.TryGetValue(bindingType, out var existing))
        {
            return existing;
        }

        var constructors = bindingType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            throw new InvalidOperationException($"Binding type '{bindingType.FullName}' has no public constructor.");
        }

        var ctor = constructors.OrderByDescending(static c => c.GetParameters().Length).First();
        var args = ctor.GetParameters().Select(p => ResolveCtorParameter(bindingType, p, context, instances)).ToArray();
        var created = ctor.Invoke(args);
        instances[bindingType] = created;
        return created;
    }

    internal static object?[] BindParameters(MethodInfo method, Match match, GherkinStep step, CancellationToken ct)
    {
        var parameters = method.GetParameters();
        var args = new object?[parameters.Length];
        var captureIndex = 1;

        for (var i = 0; i < parameters.Length; i++)
        {
            args[i] = BindSingleParameter(method, parameters[i], match, step, ct, ref captureIndex);
        }
        return args;
    }

    internal static async Task InvokeMethodAsync(object? instance, MethodInfo method, object?[] args)
    {
        object? result;
        try
        {
            result = method.Invoke(instance, args);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            return;
        }

        switch (result)
        {
            case Task task:
                await task.ConfigureAwait(false);
                break;
            case ValueTask valueTask:
                await valueTask.ConfigureAwait(false);
                break;
        }
    }

    private static void CollectMethodBindings(
        Type type, MethodInfo method, List<StepBinding> steps, List<HookBinding> beforeHooks, List<HookBinding> afterHooks)
    {
        foreach (var attr in method.GetCustomAttributes<StepDefinitionBaseAttribute>(inherit: true))
        {
            if (string.IsNullOrEmpty(attr.Expression)) { continue; }
            GherkinStepKind? kind = attr switch
            {
                GivenAttribute => GherkinStepKind.Given,
                WhenAttribute => GherkinStepKind.When,
                ThenAttribute => GherkinStepKind.Then,
                _ => null,
            };
            steps.Add(new StepBinding(kind, CompilePattern(attr.Expression), type, method));
        }

        if (method.GetCustomAttribute<BeforeScenarioAttribute>(inherit: true) is { } beforeAttr)
        {
            beforeHooks.Add(new HookBinding(beforeAttr.Order, type, method));
        }
        if (method.GetCustomAttribute<AfterScenarioAttribute>(inherit: true) is { } afterAttr)
        {
            afterHooks.Add(new HookBinding(afterAttr.Order, type, method));
        }
    }

    private static object? ResolveHookParameter(HookBinding hook, ParameterInfo parameter, TestOsBddContext context)
    {
        if (parameter.ParameterType == typeof(TestOsBddContext)) { return context; }
        if (parameter.HasDefaultValue) { return parameter.DefaultValue; }
        throw new InvalidOperationException(
            $"Cannot resolve hook parameter '{parameter.Name}' of type '{parameter.ParameterType.Name}' on {hook.DeclaringType.Name}.{hook.Method.Name}.");
    }

    private static object? ResolveCtorParameter(Type bindingType, ParameterInfo parameter, TestOsBddContext context, Dictionary<Type, object> instances)
    {
        var paramType = parameter.ParameterType;
        if (paramType == typeof(TestOsBddContext)) { return context; }
        if (paramType.IsClass && !paramType.IsAbstract && paramType != typeof(string)) { return ResolveBindingInstance(paramType, context, instances); }
        if (parameter.HasDefaultValue) { return parameter.DefaultValue; }
        throw new InvalidOperationException($"Cannot resolve constructor parameter '{parameter.Name}' ({paramType.Name}) for binding '{bindingType.Name}'.");
    }

    private static object? BindSingleParameter(
        MethodInfo method, ParameterInfo param, Match match, GherkinStep step, CancellationToken ct, ref int captureIndex)
    {
        if (param.ParameterType == typeof(CancellationToken)) { return ct; }
        if (param.ParameterType == typeof(GherkinDataTable)) { return step.Table; }
        if (captureIndex < match.Groups.Count) { return ConvertValue(match.Groups[captureIndex++].Value, param.ParameterType); }
        if (param.ParameterType == typeof(string) && step.DocString is not null) { return step.DocString; }
        if (param.HasDefaultValue) { return param.DefaultValue; }
        throw new InvalidOperationException($"Step method {method.DeclaringType?.Name}.{method.Name} expected parameter '{param.Name}' that was not captured.");
    }

    private static object? ConvertValue(string raw, Type targetType)
    {
        var nonNullType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (nonNullType == typeof(string)) { return raw; }
        if (nonNullType == typeof(int)) { return int.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture); }
        if (nonNullType == typeof(long)) { return long.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture); }
        if (nonNullType == typeof(double)) { return double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture); }
        if (nonNullType == typeof(decimal)) { return decimal.Parse(raw, NumberStyles.Number, CultureInfo.InvariantCulture); }
        if (nonNullType == typeof(bool)) { return bool.Parse(raw); }
        if (nonNullType == typeof(TimeSpan)) { return CoreBrainSteps.ParseDuration(raw); }
        return nonNullType.IsEnum ? Enum.Parse(nonNullType, raw, ignoreCase: true) : Convert.ChangeType(raw, nonNullType, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\{(string|int|float|word)\}", RegexOptions.CultureInvariant)]
    private static partial Regex CucumberPlaceholderRegex();

    internal sealed record StepBinding(GherkinStepKind? Kind, Regex Regex, Type DeclaringType, MethodInfo Method);
    internal sealed record HookBinding(int Order, Type DeclaringType, MethodInfo Method);
    internal sealed record BindingCatalog(IReadOnlyList<StepBinding> Steps, IReadOnlyList<HookBinding> BeforeScenarioHooks, IReadOnlyList<HookBinding> AfterScenarioHooks);
}
