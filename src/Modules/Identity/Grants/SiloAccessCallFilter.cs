using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace IntoChat.OS.Modules.Identity.Grants;

public sealed class SiloAccessCallFilter(ICallerAmbient callerAmbient) : IIncomingGrainCallFilter
{
    private static readonly (Type Contract, string Method)[] Callerless =
    [
        (typeof(IRemindable), nameof(IRemindable.ReceiveReminder)),
        (typeof(INeuronHostCatalog), nameof(INeuronHostCatalog.HostType)),
        (typeof(ICompiledTypeTable), nameof(ICompiledTypeTable.HostType)),
    ];

    private readonly ICallerAmbient _callerAmbient = callerAmbient ?? throw new ArgumentNullException(nameof(callerAmbient));

    public async Task Invoke(IIncomingGrainCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (IsSystemGrain(context)) { await context.Invoke(); return; }

        if (IsInSiloGrainTimerTick(context))
        {
            using (SiloOrigin.Enter()) { await context.Invoke(); }
            return;
        }

        if (!SiloOrigin.IsCurrent)
        {
            throw new UnauthorizedAccessException($"'{Name(context)}' was not sent by this silo process: an OS silo has no external callers.");
        }

        if (IsOrleansPlumbing(context)) { await context.Invoke(); return; }

        RequireAdmitted(context);
        if (context.Grain is not INeuronHost) { AuthorizeGrainCall(context); }
        await context.Invoke();
    }

    private static bool IsSystemGrain(IIncomingGrainCallContext context)
    {
        if (Orleans.Runtime.SystemTargetGrainId.TryParse(context.TargetId, out _)) { return true; }
        var targetTypeStr = context.TargetId.Type.ToString();
        return targetTypeStr is not null
            && (targetTypeStr.StartsWith("sys.", StringComparison.OrdinalIgnoreCase)
                || targetTypeStr.StartsWith("orleans.", StringComparison.OrdinalIgnoreCase));
    }

    private void RequireAdmitted(IIncomingGrainCallContext context)
    {
        if (_callerAmbient.Current is null && !Listed(Callerless, context))
        {
            throw new UnauthorizedAccessException($"Unstamped call to '{Name(context)}' carried no caller provenance.");
        }
    }

    private static bool IsInSiloGrainTimerTick(IIncomingGrainCallContext context)
        => context.Grain is not null
            && context.SourceId is { } sourceId
            && sourceId == context.TargetId
            && context.Request is { } request
            && request.GetType() is { FullName: "Orleans.Runtime.GrainTimer+TimerTickInvoker" } requestType
            && IsOrleans(requestType)
            && context.InterfaceMethod.DeclaringType is { FullName: "Orleans.Runtime.IGrainTimerInvoker" } declaringType
            && IsOrleans(declaringType)
            && string.Equals(context.InterfaceMethod.Name, "InvokeCallbackAsync", StringComparison.Ordinal);

    private static bool IsOrleansPlumbing(IIncomingGrainCallContext context)
        => (context.InterfaceMethod.DeclaringType is { } contract && typeof(IGrainExtension).IsAssignableFrom(contract) && IsOrleans(contract))
            || (context.Grain is { } grain && IsOrleans(grain.GetType()));

    private static bool IsOrleans(Type type)
        => type.Assembly.GetName().Name is { } assembly
            && (assembly.StartsWith("Orleans.", StringComparison.Ordinal) || assembly.StartsWith("Microsoft.Orleans.", StringComparison.Ordinal));

    private static bool Is(IIncomingGrainCallContext context, Type contract, string method)
        => context.InterfaceMethod.DeclaringType == contract && context.InterfaceMethod.Name == method;

    private static bool Listed((Type Contract, string Method)[] list, IIncomingGrainCallContext context)
    {
        foreach (var (contract, method) in list)
        {
            if (Is(context, contract, method)) { return true; }
        }

        return false;
    }

    private static string Name(IIncomingGrainCallContext context)
        => $"{context.InterfaceMethod.DeclaringType?.Name}.{context.InterfaceMethod.Name}";

    private void AuthorizeGrainCall(IIncomingGrainCallContext context)
    {
        if (Listed(Callerless, context)) { return; }

        var caller = _callerAmbient.Current;
        var method = context.InterfaceMethod;
        var contract = method.DeclaringType;

        if ((method.IsDefined(typeof(InternalAttribute), false) || contract?.IsDefined(typeof(InternalAttribute), false) == true)
            && caller is not { Actor: Actor.Kernel or Actor.Module })
        {
            throw new UnauthorizedAccessException($"Internal grain operation '{Name(context)}' requires a Kernel or Module caller.");
        }

        if ((method.IsDefined(typeof(PersonOnlyAttribute), false) || contract?.IsDefined(typeof(PersonOnlyAttribute), false) == true)
            && (caller is null || caller.Actor is not (Actor.Person or Actor.Kernel) || (caller.Actor is Actor.Person p && AppPrincipal.IsApp(p.Principal))))
        {
            throw new UnauthorizedAccessException($"Person-only grain operation '{Name(context)}' requires a Person or Kernel caller.");
        }

        AuthorizeZeroTokenContractAccess(context, caller, contract);
    }

    private static void AuthorizeZeroTokenContractAccess(IIncomingGrainCallContext context, Caller? caller, Type? contract)
    {
        if (caller is not null && CapabilityGrantPolicy.IsAppCaller(caller)
            && (CapabilityGrantPolicy.IsSecretTypeName(contract?.Namespace)
                || contract == typeof(Contracts.Entries.IBrainEntries)
                || contract == typeof(Contracts.Integrations.IIntegration)
                || contract == typeof(Contracts.Keys.IBrainKeys)
                || contract == typeof(Contracts.Keys.IBrainKeysCrypto)))
        {
            throw new UnauthorizedAccessException($"Zero-token guard denied app caller access to '{Name(context)}'.");
        }
    }
}
