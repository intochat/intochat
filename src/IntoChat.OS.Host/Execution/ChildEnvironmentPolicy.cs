using System.Diagnostics;

namespace IntoChat.OS.Host.Execution;

/// <summary>
/// Centralized child-process environment scrubbing policy shared across desktop, kernel,
/// sandbox runners, candidate hosts, and Aspire hosting so parent custody secrets never leak
/// into child processes.
/// </summary>
public static class ChildEnvironmentPolicy
{
    private static readonly string[] ExactBlockedNames =
    [
        "IntoChatOS__MasterKey",
        "INTOCHATOS_MASTER_KEY",
        "INTOCHAT_PRESENCE_TOKEN",
        "INTOCHAT_PRESENCE_TOKEN_HASH",
        "IntoChatOS__Security__PresenceTokenHash",
        "IntoChatOS__Security__PresenceTokenFile",
        "IntoChatOS__Authority__PresenceToken",
    ];

    /// <summary>
    /// Returns true when an environment variable name is a host custody master key or presence proof secret
    /// that must never be forwarded from host secrets into isolated candidate processes or containers.
    /// </summary>
    public static bool IsHostCustodySecret(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        foreach (var exact in ExactBlockedNames)
        {
            if (string.Equals(name, exact, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] NeverForwardedSubstrings =
    [
        "MASTERKEY",
        "MASTER_KEY",
        "PRESENCE_TOKEN",
        "PRESENCE_HASH",
        "PRESENCETOKEN",
    ];

    /// <summary>
    /// The parent variables a cloud CLI (pulumi, az, the Azure SDK credential chain) authenticates with: cloud
    /// provider credentials an operator or CI set for that CLI, forwarded through <see cref="HostProcessRequest.Forward"/>.
    /// </summary>
    public static IReadOnlyList<string> CloudCliVariables { get; } =
    [
        "PULUMI_*",
        "ARM_*",
        "AZURE_*",
        "ACTIONS_ID_TOKEN_REQUEST_*",
    ];

    /// <summary>
    /// Returns true for the names no caller may forward to a child even explicitly: the host custody master key,
    /// presence proofs and every <c>IntoChatOS__</c> host setting.
    /// </summary>
    public static bool IsNeverForwarded(string? name)
    {
        if (IsHostCustodySecret(name) || name!.StartsWith("IntoChatOS__", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var part in NeverForwardedSubstrings)
        {
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] BlockedPrefixes =
    [
        "IntoChatOS__",
        "SANDBOX_",
        "DIGITALBRAIN_",
    ];

    private static readonly string[] BlockedSubstrings =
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
    ];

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

    /// <summary>Returns true when an environment variable is an explicit per-session <c>IntoChat.OS.Sandbox</c> worker bootstrap parameter.</summary>
    public static bool IsAllowedSandboxBootstrapVariable(string? name)
        => name is not null
            && (string.Equals(name, "SANDBOX_ENROLL_KEY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "SANDBOX_UNIX_SOCKET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "SANDBOX_CONTRACTS_DIR", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "SANDBOX_KERNEL_URL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "SANDBOX_KERNEL_UDS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "SANDBOX_WORKSPACE_ROOTS", StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns true when an environment variable name belongs to custody secrets, tokens, or host config prefixes.</summary>
    public static bool IsBlockedSecretVariableName(string? name)
    {
        if (IsCustodyOrCredentialName(name))
        {
            return true;
        }

        foreach (var prefix in BlockedPrefixes)
        {
            if (name!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns true when an environment variable name is a custody key, presence token/hash, or credential.</summary>
    public static bool IsCustodyOrCredentialName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        foreach (var exact in ExactBlockedNames)
        {
            if (string.Equals(name, exact, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var suffix in BlockedSuffixes)
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var part in BlockedSubstrings)
        {
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes blocked secret environment variables from a <see cref="ProcessStartInfo"/>.</summary>
    public static void Scrub(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        ScrubCore(startInfo.Environment, IsBlockedSecretVariableName);
    }

    /// <summary>Removes blocked secret environment variables from a nullable string environment dictionary.</summary>
    public static void Scrub(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ScrubCore(environment, IsBlockedSecretVariableName);
    }

    /// <summary>Removes blocked secret environment variables from a string environment dictionary.</summary>
    public static void ScrubDictionary(IDictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ScrubCore(environment, IsBlockedSecretVariableName);
    }

    /// <summary>Removes blocked secret environment variables from an Aspire object-valued environment dictionary.</summary>
    public static void ScrubObjects(IDictionary<string, object> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ScrubCore(environment, IsBlockedSecretVariableName);
    }

    /// <summary>
    /// Removes custody keys, presence proofs, and credentials while preserving non-secret
    /// host-copied options for isolated candidate containers.
    /// </summary>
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
            environment.Remove(key);
        }
    }
}
