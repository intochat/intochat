using System.Buffers;
using System.Collections.Frozen;
using System.Diagnostics;

namespace IntoChat.OS.Boot.Contracts;

public static class ChildEnvironmentPolicy
{
    private static readonly FrozenSet<string> ExactBlockedNames = FrozenSet.ToFrozenSet(
    [
        "IntoChatOS__MasterKey",
        "INTOCHATOS_MASTER_KEY",
        "INTOCHAT_PRESENCE_TOKEN",
        "INTOCHAT_PRESENCE_TOKEN_HASH",
        "IntoChatOS__Security__PresenceTokenHash",
        "IntoChatOS__Security__PresenceTokenFile",
        "IntoChatOS__Authority__PresenceToken",
    ], StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<string> NeverForwardedSubstrings = SearchValues.Create(
    [
        "MASTERKEY",
        "MASTER_KEY",
        "PRESENCE_TOKEN",
        "PRESENCE_HASH",
        "PRESENCETOKEN",
    ], StringComparison.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> AllowedSandboxBootstrapNames = FrozenSet.ToFrozenSet(
    [
        "SANDBOX_ENROLL_KEY",
        "SANDBOX_UNIX_SOCKET",
        "SANDBOX_CONTRACTS_DIR",
        "SANDBOX_KERNEL_URL",
        "SANDBOX_KERNEL_UDS",
        "SANDBOX_WORKSPACE_ROOTS",
    ], StringComparer.OrdinalIgnoreCase);

    private static readonly string[] BlockedPrefixes =
    [
        "IntoChatOS__",
        "SANDBOX_",
        "DIGITALBRAIN_",
    ];

    private static readonly SearchValues<string> BlockedSubstrings = SearchValues.Create(
    [
        "MASTERKEY",
        "MASTER_KEY",
        "PRESENCE_TOKEN",
        "PRESENCE_HASH",
        "CONNECTIONSTRING",
        "CONNECTION_STRING",
        "PRIVATE_KEY",
        "API_KEY",
        "SECRET",
        "PASSWORD",
        "ACCESS_KEY",
        "AUTH_TOKEN",
        "CREDENTIAL",
        "SERVICE_ASSERTION",
    ], StringComparison.OrdinalIgnoreCase);

    private static readonly string[] BlockedSuffixes =
    [
        "_KEY",
        "_TOKEN",
        "_SECRET",
        "_PASSWORD",
        "_APIKEY",
        "_CREDENTIAL",
        "_CREDENTIALS",
    ];

    public static IReadOnlyList<string> CloudCliVariables { get; } =
    [
        "PULUMI_*",
        "ARM_*",
        "AZURE_*",
        "ACTIONS_ID_TOKEN_REQUEST_*",
    ];

    public static bool IsHostCustodySecret(string? name)
        => string.IsNullOrWhiteSpace(name) || ExactBlockedNames.Contains(name);

    public static bool IsNeverForwarded(string? name)
        => IsHostCustodySecret(name)
            || name!.StartsWith("IntoChatOS__", StringComparison.OrdinalIgnoreCase)
            || name.AsSpan().ContainsAny(NeverForwardedSubstrings);

    public static bool IsAllowedSandboxBootstrapVariable(string? name)
        => name is not null && AllowedSandboxBootstrapNames.Contains(name);

    public static bool IsBlockedSecretVariableName(string? name)
        => IsCustodyOrCredentialName(name)
            || BlockedPrefixes.Any(prefix => name!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    public static bool IsCustodyOrCredentialName(string? name)
        => IsHostCustodySecret(name)
            || BlockedSuffixes.Any(suffix => name!.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            || name!.AsSpan().ContainsAny(BlockedSubstrings);

    public static void Scrub(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        ScrubCore(startInfo.Environment, IsBlockedSecretVariableName);
    }

    public static void Scrub<TValue>(IDictionary<string, TValue> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ScrubCore(environment, IsBlockedSecretVariableName);
    }

    public static void ScrubDictionary(IDictionary<string, string> environment)
        => Scrub(environment);

    public static void ScrubObjects(IDictionary<string, object> environment)
        => Scrub(environment);

    public static void ScrubCustodyAndSecretVariables(IDictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ScrubCore(environment, IsCustodyOrCredentialName);
    }

    private static void ScrubCore<TValue>(IDictionary<string, TValue> environment, Func<string?, bool> predicate)
    {
        List<string>? toRemove = null;
        foreach (var key in environment.Keys)
        {
            if (predicate(key))
            {
                toRemove ??= [];
                toRemove.Add(key);
            }
        }

        if (toRemove is null)
        {
            return;
        }

        foreach (var key in toRemove)
        {
            _ = environment.Remove(key);
        }
    }
}
