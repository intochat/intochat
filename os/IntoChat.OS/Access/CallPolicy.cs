using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Kernel;

internal static class CallPolicy
{
    internal static bool IsReadOnly(MethodInfo contractMethod, MethodInfo? implementationMethod)
        => HasAttributeFullName(contractMethod, "Orleans.Concurrency.ReadOnlyAttribute")
        || (implementationMethod is not null && HasAttributeFullName(implementationMethod, "Orleans.Concurrency.ReadOnlyAttribute"));

    private static bool HasAttributeFullName(MethodInfo method, string fullName)
    {
        foreach (var attr in method.GetCustomAttributes(inherit: false))
        {
            if (string.Equals(attr.GetType().FullName, fullName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool Marked<TAttribute>(MethodInfo contractMethod, MethodInfo? implementationMethod) where TAttribute : Attribute
        => contractMethod.IsDefined(typeof(TAttribute), false)
        || (implementationMethod?.IsDefined(typeof(TAttribute), false) ?? false);

    internal static bool IsPersonOnly(Type contract, MethodInfo method, MethodInfo? implementation)
        => Marked<PersonOnlyAttribute>(method, implementation)
        || (contract.IsDefined(typeof(PersonOnlyAttribute), inherit: false)
            && !Marked<InternalAttribute>(method, implementation));

    public static OperationAccess AccessOf(Type contract, MethodInfo method)
        => AccessOf(contract, method, implementation: null);

    internal static OperationAccess AccessOf(Type contract, MethodInfo method, MethodInfo? implementation)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(method);

        var attr = method.GetCustomAttribute<AccessAttribute>(inherit: false)
            ?? implementation?.GetCustomAttribute<AccessAttribute>(inherit: false)
            ?? contract.GetCustomAttribute<AccessAttribute>(inherit: false);

        return attr switch
        {
            PublicAttribute => OperationAccess.Public,
            SharedAttribute => OperationAccess.Shared,
            InternalAttribute => OperationAccess.Internal,
            PerAccountAttribute => OperationAccess.Internal,
            _ => contract.IsVisible ? OperationAccess.Owner : OperationAccess.Internal,
        };
    }

    internal static MethodInfo? FindImplementationMethod(Type targetClass, MethodInfo interfaceMethod)
    {
        var ifaceParams = interfaceMethod.GetParameters();
        var ifaceFullName = interfaceMethod.DeclaringType?.FullName;
        var explicitSuffix = "." + interfaceMethod.Name;
        for (var level = targetClass; level is not null && level != typeof(object); level = level.BaseType)
        {
            if (!IntoChat.Contracts.AssemblyTypeRegistry.TryGetPreserved(level, out var preserved)) { continue; }
            foreach (var candidate in preserved.Type.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (((ifaceFullName is not null && candidate.Name == ifaceFullName + explicitSuffix) || candidate.Name.EndsWith(explicitSuffix, StringComparison.Ordinal))
                    && ParametersEqual(candidate.GetParameters(), ifaceParams)) { return candidate; }
            }
        }

        for (var level = targetClass; level is not null && level != typeof(object); level = level.BaseType)
        {
            if (!IntoChat.Contracts.AssemblyTypeRegistry.TryGetPreserved(level, out var preserved)) { continue; }
            foreach (var candidate in preserved.Type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (candidate.Name == interfaceMethod.Name && ParametersEqual(candidate.GetParameters(), ifaceParams)) { return candidate; }
            }
        }

        return null;
    }

    internal static bool IsDisposeMethod(MethodInfo method)
    {
        if (method.GetParameters().Length != 0)
        {
            return false;
        }

        return (method.Name == nameof(IDisposable.Dispose) && method.ReturnType == typeof(void))
            || (method.Name == nameof(IAsyncDisposable.DisposeAsync) && method.ReturnType == typeof(ValueTask));
    }

    private static bool ParametersEqual(ParameterInfo[] left, ParameterInfo[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (left[i].ParameterType != right[i].ParameterType)
            {
                return false;
            }
        }

        return true;
    }
}
