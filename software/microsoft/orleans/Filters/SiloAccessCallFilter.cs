using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace Microsoft.Software.Orleans.Filters;

internal sealed class SiloAccessCallFilter(ICallerAmbient callerAmbient, ICallerCarrier? callerCarrier = null) : IIncomingGrainCallFilter
{
    private readonly record struct GrainAccessFlags(bool IsInternal, bool IsPersonOnly, bool IsSecret);

    private static readonly ConcurrentDictionary<MethodInfo, GrainAccessFlags> FlagsCache = new();
    private readonly ICallerAmbient _callerAmbient = callerAmbient ?? throw new ArgumentNullException(nameof(callerAmbient));
    private readonly ICallerCarrier? _callerCarrier = callerCarrier;

    public Task Invoke(IIncomingGrainCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (IsOrleansOrInfrastructure(context))
        {
            return InvokeOrleansCallbackAsync(context);
        }

        var caller = _callerAmbient.Current
            ?? throw new UnauthorizedAccessException($"Unstamped call to '{Name(context)}' carried no caller provenance.");

        AuthorizeGrainCall(context, caller);
        return context.Invoke();
    }

    private async Task InvokeOrleansCallbackAsync(IIncomingGrainCallContext context)
    {
        if (_callerCarrier is not null
            && _callerAmbient.Current is null
            && IsTimerOrReminderCallback(context)
            && NeuronId.TryParse(context.TargetId.Key.ToString(), null, out var neuronId))
        {
            using var kernelScope = _callerCarrier.EnterKernelScope(clearCaller: false);
            using var callerScope = _callerCarrier.Enter(Caller.OfKernel(neuronId.Brain, via: neuronId));
            await context.Invoke();
            return;
        }

        await context.Invoke();
    }

    private static bool IsOrleansOrInfrastructure(IIncomingGrainCallContext context)
    {
        if (SystemTargetGrainId.TryParse(context.TargetId, out _)) { return true; }

        var contract = context.InterfaceMethod.DeclaringType;
        if (contract is not null
            && (contract == typeof(IRemindable)
                || contract.Assembly == typeof(OrleansBrainFactory).Assembly
                || IsOrleansAssembly(contract)))
        {
            return true;
        }

        if (context.Grain is { } grain && IsOrleansAssembly(grain.GetType())) { return true; }

        var targetType = context.TargetId.Type.ToString();
        return targetType is not null
            && (targetType.StartsWith("sys.", StringComparison.OrdinalIgnoreCase)
                || targetType.StartsWith("orleans.", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsTimerOrReminderCallback(IIncomingGrainCallContext context)
    {
        var contract = context.InterfaceMethod.DeclaringType;
        return contract == typeof(IRemindable)
            || (contract is not null && IsOrleansAssembly(contract)
                && string.Equals(contract.Name, "IGrainTimerInvoker", StringComparison.Ordinal));
    }

    private static bool IsOrleansAssembly(Type type)
        => type.Assembly.GetName().Name is { } assembly
            && (assembly.StartsWith("Orleans.", StringComparison.Ordinal) || assembly.StartsWith("Microsoft.Orleans.", StringComparison.Ordinal));

    private static string Name(IIncomingGrainCallContext context)
        => $"{context.InterfaceMethod.DeclaringType?.Name}.{context.InterfaceMethod.Name}";

    private static GrainAccessFlags ResolveFlags(MethodInfo method)
    {
        var contract = method.DeclaringType;
        var isInternal = method.IsDefined(typeof(InternalAttribute), false)
            || contract?.IsDefined(typeof(InternalAttribute), false) == true;
        var isPersonOnly = method.IsDefined(typeof(PersonOnlyAttribute), false)
            || contract?.IsDefined(typeof(PersonOnlyAttribute), false) == true;
        var isSecret = contract is not null && contract.IsDefined(typeof(SecretAttribute), false);
        return new GrainAccessFlags(isInternal, isPersonOnly, isSecret);
    }

    private static void AuthorizeGrainCall(IIncomingGrainCallContext context, Caller caller)
    {
        var flags = FlagsCache.GetOrAdd(context.InterfaceMethod, ResolveFlags);

        if (flags.IsInternal && caller.Actor is not (Actor.Kernel or Actor.Module))
        {
            throw new UnauthorizedAccessException($"Internal grain operation '{Name(context)}' requires a Kernel or Module caller.");
        }

        if (flags.IsPersonOnly && (caller.Actor is not (Actor.Person or Actor.Kernel) || caller.IsApp))
        {
            throw new UnauthorizedAccessException($"Person-only grain operation '{Name(context)}' requires a Person or Kernel caller.");
        }

        if (flags.IsSecret && caller.IsApp)
        {
            throw new UnauthorizedAccessException($"Zero-token guard denied app caller access to '{Name(context)}'.");
        }
    }
}
