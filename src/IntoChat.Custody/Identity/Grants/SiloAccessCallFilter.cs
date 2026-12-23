using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Access;
using IntoChat.Capabilities;
using IntoChat.Host.Persistence;

namespace IntoChat.Modules.Identity.Grants;

public sealed class SiloAccessCallFilter(ICallerAmbient callerAmbient) : IIncomingGrainCallFilter
{
    private readonly ICallerAmbient _callerAmbient = callerAmbient ?? throw new ArgumentNullException(nameof(callerAmbient));

    public Task Invoke(IIncomingGrainCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (IsOrleansOrInfrastructure(context)) { return context.Invoke(); }

        var caller = _callerAmbient.Current
            ?? throw new UnauthorizedAccessException($"Unstamped call to '{Name(context)}' carried no caller provenance.");

        AuthorizeGrainCall(context, caller);
        return context.Invoke();
    }

    private static bool IsOrleansOrInfrastructure(IIncomingGrainCallContext context)
    {
        if (Orleans.Runtime.SystemTargetGrainId.TryParse(context.TargetId, out _)) { return true; }

        var contract = context.InterfaceMethod.DeclaringType;
        if (contract == typeof(IRemindable)
            || contract == typeof(INeuronPersistentStateGrain)
            || contract?.Assembly == typeof(OrleansBrainFactory).Assembly)
        {
            return true;
        }

        if (contract is not null && typeof(IGrainExtension).IsAssignableFrom(contract) && IsOrleansAssembly(contract)) { return true; }
        if (context.Grain is { } grain && IsOrleansAssembly(grain.GetType())) { return true; }

        var targetType = context.TargetId.Type.ToString();
        return targetType is not null
            && (targetType.StartsWith("sys.", StringComparison.OrdinalIgnoreCase)
                || targetType.StartsWith("orleans.", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsOrleansAssembly(Type type)
        => type.Assembly.GetName().Name is { } assembly
            && (assembly.StartsWith("Orleans.", StringComparison.Ordinal) || assembly.StartsWith("Microsoft.Orleans.", StringComparison.Ordinal));

    private static string Name(IIncomingGrainCallContext context)
        => $"{context.InterfaceMethod.DeclaringType?.Name}.{context.InterfaceMethod.Name}";

    private static void AuthorizeGrainCall(IIncomingGrainCallContext context, Caller caller)
    {
        var method = context.InterfaceMethod;
        var contract = method.DeclaringType;

        if ((method.IsDefined(typeof(InternalAttribute), false) || contract?.IsDefined(typeof(InternalAttribute), false) == true)
            && caller.Actor is not (Actor.Kernel or Actor.Module))
        {
            throw new UnauthorizedAccessException($"Internal grain operation '{Name(context)}' requires a Kernel or Module caller.");
        }

        if ((method.IsDefined(typeof(PersonOnlyAttribute), false) || contract?.IsDefined(typeof(PersonOnlyAttribute), false) == true)
            && (caller.Actor is not (Actor.Person or Actor.Kernel) || (caller.Actor is Actor.Person p && AppPrincipal.IsApp(p.Principal))))
        {
            throw new UnauthorizedAccessException($"Person-only grain operation '{Name(context)}' requires a Person or Kernel caller.");
        }

        if (CapabilityGrantPolicy.IsAppCaller(caller) && CapabilityGrantPolicy.IsSecretContract(contract))
        {
            throw new UnauthorizedAccessException($"Zero-token guard denied app caller access to '{Name(context)}'.");
        }
    }
}
