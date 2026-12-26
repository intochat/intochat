using System.Reflection;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Access;

public static class AccessQuery
{
    public static bool CanCall(Caller caller, NeuronId target, Type contract, MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(method);

        var access = CallPolicy.AccessOf(contract, method);
        if (!AccessPolicy.Decide(caller, target, access).Allowed) { return false; }
        if (CallPolicy.IsPersonOnly(contract, method, implementation: null) && !caller.CanInvokePersonOnly(target.Brain)) { return false; }
        if (caller.Actor is not Actor.Kernel && caller.Brain != target.Brain && !target.Brain.IsSystem)
        {
            return access is OperationAccess.Public or OperationAccess.Shared
                && contract.IsDefined(typeof(ShareableAttribute), inherit: false)
                && (method.DeclaringType == contract || method.DeclaringType?.IsDefined(typeof(ShareableAttribute), inherit: false) == true);
        }
        return true;
    }
}
