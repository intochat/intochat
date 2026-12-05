using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using Orleans;

namespace IntoChat.OS.Modules.Identity.Grants;

// The silo's admission rule for grain calls. An OS silo has no external callers: the product ships no out-of-process cluster
// client (the command-line host calls the edge), so a grain call this silo process did not send (SiloOrigin) is refused, whatever
// caller it states and whichever port it came in on. SingleSiloGuard keeps the silo alone in its cluster, which is what makes
// "sent by this process" the same as "sent from inside". Of the calls the process sent, every grain method needs a stamped caller,
// except the entries below. Grants are not decided here: a neuron contract call is admitted by GrantAccessAdmissionStage, which the
// framework AccessGate runs inside the host grain on this silo exactly as it does on TestOS.
public sealed class SiloAccessCallFilter(ICallerAmbient callerAmbient) : IIncomingGrainCallFilter
{
    // Entry points that take a call with no caller. Each is sent by this silo process itself.
    private static readonly (Type Contract, string Method)[] Callerless =
    [
        // The Orleans reminder service delivers a tick and knows no caller; the host grain runs it as the scheduler of its brain.
        (typeof(IRemindable), nameof(IRemindable.ReceiveReminder)),
        // Which host grain type serves a neuron type: a proxy asks before it stamps the hop, and the answer is build metadata.
        (typeof(INeuronHostCatalog), nameof(INeuronHostCatalog.HostType)),
        (typeof(ICompiledTypeTable), nameof(ICompiledTypeTable.HostType)),
    ];

    private readonly ICallerAmbient _callerAmbient = callerAmbient ?? throw new ArgumentNullException(nameof(callerAmbient));

    public async Task Invoke(IIncomingGrainCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // 1. Ignore Orleans internal system grains
        if (Orleans.Runtime.SystemTargetGrainId.TryParse(context.TargetId, out _))
        {
            await context.Invoke();
            return;
        }

        var targetTypeStr = context.TargetId.Type.ToString();
        if (targetTypeStr is not null &&
            (targetTypeStr.StartsWith("sys.", StringComparison.OrdinalIgnoreCase) ||
             targetTypeStr.StartsWith("orleans.", StringComparison.OrdinalIgnoreCase)))
        {
            await context.Invoke();
            return;
        }

        // 1b. In-silo Orleans GrainTimer ticks dispatch directly via InsideRuntimeClient without running
        // IOutgoingGrainCallFilter (so SiloOrigin is not stamped). Only genuine self-targeted ticks on a live
        // grain instance invoking Orleans.Runtime.IGrainTimerInvoker.InvokeCallbackAsync are admitted, and we
        // enter SiloOrigin for the callback so outbound neuron hops made inside the timer carry silo origin.
        if (IsInSiloGrainTimerTick(context))
        {
            using (SiloOrigin.Enter())
            {
                await context.Invoke();
            }
            return;
        }

        // 2. Nothing from outside this process, on any port: no grain, no Orleans grain, no neuron contract.
        if (!SiloOrigin.IsCurrent)
        {
            throw new UnauthorizedAccessException($"'{Name(context)}' was not sent by this silo process: an OS silo has no external callers.");
        }

        // 3. Orleans' own plumbing: its grain extensions (stream enumeration, call cancellation) ride on an admitted call, and the
        // grains it implements itself (management, the dashboard when a host turns it on) hold no brain's state.
        if (IsOrleansPlumbing(context))
        {
            await context.Invoke();
            return;
        }

        // 4. Every grain method: refused without a caller. A neuron host's operations are then admitted by the AccessGate in the
        // host grain; any other grain enforces [Internal], [PersonOnly], and zero-token app isolation directly.
        RequireAdmitted(context);
        if (context.Grain is not INeuronHost)
        {
            AuthorizeGrainCall(context);
        }

        await context.Invoke();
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
        if (Listed(Callerless, context))
        {
            return;
        }

        var caller = _callerAmbient.Current;
        var method = context.InterfaceMethod;
        var contract = method.DeclaringType;

        var isInternal = method.IsDefined(typeof(InternalAttribute), inherit: false)
            || (contract is not null && contract.IsDefined(typeof(InternalAttribute), inherit: false));
        if (isInternal && caller is not { Actor: Actor.Kernel or Actor.Module })
        {
            throw new UnauthorizedAccessException($"Internal grain operation '{Name(context)}' requires a Kernel or Module caller.");
        }

        var isPersonOnly = method.IsDefined(typeof(PersonOnlyAttribute), inherit: false)
            || (contract is not null && contract.IsDefined(typeof(PersonOnlyAttribute), inherit: false));
        if (isPersonOnly && (caller is null || caller.Actor is not (Actor.Person or Actor.Kernel)
            || (caller.Actor is Actor.Person person && AppPrincipal.IsApp(person.Principal))))
        {
            throw new UnauthorizedAccessException($"Person-only grain operation '{Name(context)}' requires a Person or Kernel caller.");
        }

        if (caller is not null && CapabilityGrantPolicy.IsAppCaller(caller)
            && (CapabilityGrantPolicy.IsSecretTypeName(contract?.Namespace)
                || contract == typeof(Contracts.Entries.IBrainEntries)
                || contract == typeof(Contracts.Integrations.IIntegration)
                || contract == typeof(Contracts.Keys.IBrainKeys)
                || contract == typeof(Contracts.Keys.IBrainKeysCrypto)))
        {
            throw new UnauthorizedAccessException(
                $"Zero-token guard denied app caller access to '{Name(context)}'.");
        }
    }
}
