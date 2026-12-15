using System.Reflection;
using DigitalBrain.Kernel;

namespace DigitalBrain.Access;

/// <summary>
/// The pure pre-grant query "may this caller invoke this operation of this neuron", using the same predicates the kernel applies per call.
/// Grants and offers are not consulted (they need I/O and are still enforced by the admission stages at call time).
/// </summary>
public static class AccessQuery
{
    /// <summary>
    /// Returns <see langword="true"/> only when the kernel's own call predicates would admit <paramref name="caller"/> calling
    /// <paramref name="method"/> on <paramref name="contract"/> of <paramref name="target"/>: the operation's <see cref="AccessAttribute"/>
    /// access through <see cref="AccessPolicy.Decide"/>, <see cref="PersonOnlyAttribute"/> through
    /// <see cref="Caller.CanInvokePersonOnly"/>, and the cross-brain <see cref="ShareableAttribute"/> wall.
    /// </summary>
    public static bool CanCall(Caller caller, NeuronId target, Type contract, MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(method);

        var access = CallPolicy.AccessOf(contract, method);
        if (!AccessPolicy.Decide(caller, target, access).Allowed)
        {
            return false;
        }

        if (CallPolicy.IsPersonOnly(contract, method, implementation: null) && !caller.CanInvokePersonOnly(target.Brain))
        {
            return false;
        }

        // The cross-brain wall runs after AccessPolicy at call time; Public/Shared pass Decide regardless of brain, so the
        // [Shareable] contract/method opt-in and the system-target exemption are checked here too.
        if (caller.Actor is not Actor.Kernel && caller.Brain != target.Brain && !target.Brain.IsSystem)
        {
            var crosses = access is OperationAccess.Public or OperationAccess.Shared
                && contract.IsDefined(typeof(ShareableAttribute), inherit: false)
                && (method.DeclaringType == contract || method.DeclaringType?.IsDefined(typeof(ShareableAttribute), inherit: false) == true);
            if (!crosses)
            {
                return false;
            }
        }

        return true;
    }
}
