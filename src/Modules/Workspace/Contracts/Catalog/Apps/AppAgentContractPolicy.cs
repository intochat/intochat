using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Web;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The universal agent capability baseline and the fail-closed allowlist built from it. Every owner-trusted agent (Ino, a custom
/// specialist, a squad lead or member) acts on the same baseline; agents differ by persona, memory scope and preferred contracts.
/// A specialist's declared <see cref="AppAgent.AllowedContracts"/> are preferences inside the baseline and never widen it:
/// identity, secrets, custody, settings, host/kernel, confirmation and device-shell contracts are not in it and are always denied.
/// A cross-brain shared thread confines every agent to its room tools whatever this baseline says.
/// </summary>
public static class AppAgentContractPolicy
{
    private static readonly string[] BaselineContracts =
    [
        typeof(IData).FullName!,
        typeof(IFiles).FullName!,
        typeof(IFocus).FullName!,
        typeof(IBrainMemory).FullName!,
        typeof(IWork).FullName!,
        typeof(IUiIntrospector).FullName!,
        "IntoChat.Aspire.IAspire",
        typeof(Trace.ITraceReader).FullName!,
        typeof(Tasks.ITasks).FullName!,
        typeof(IGitHubRepo).FullName!,
        typeof(IGitHubIssue).FullName!,
        typeof(IGitHubPullRequest).FullName!,
        typeof(IMcpToolConnection).FullName!,
        typeof(IArtCraftStudio).FullName!,
        typeof(IWebSearch).FullName!,
        typeof(IWebRead).FullName!,
        typeof(ICodeGraph).FullName!,
        typeof(Flutter.IFlutter).FullName!,
        typeof(Behaviors.ISkill).FullName!,
        typeof(Behaviors.IBehaviorAuthoring).FullName!,
        typeof(Behaviors.ILiveChartWriter).FullName!,
    ];

    private static readonly string[] SpecialistExtraContracts =
    [
        typeof(IMemory).FullName!,
        typeof(IMemoryEntry).FullName!,
        typeof(IPersonalMemory).FullName!,
        typeof(IWorkingMemory).FullName!,
        typeof(ISessionJournal).FullName!,
    ];

    private static readonly string[] AllAllowedContracts =
    [
        .. BaselineContracts[..6],
        .. SpecialistExtraContracts,
        .. BaselineContracts[6..],
    ];

    private static readonly string[] CuratedContexts =
    [
        "context/user.profile",
        "context/working.memory",
        "context/session.journal",
        "context/conversation.summary",
        "context/conversation.inference",
        "context/apps.capabilities",
        "context/security.posture",
        "context/ui.focus",
        "context/ui.state",
        "context/memory.recall",
        "context/personal.standing",
    ];

    private static readonly HashSet<string> AllowedSet = new(AllAllowedContracts, StringComparer.Ordinal);

    /// <summary>The universal agent capability baseline, in the order agents are given it.</summary>
    public static string[] UniversalBaselineContracts => [.. BaselineContracts];

    /// <summary>The universal owner-trusted agent context baseline.</summary>
    public static string[] UniversalBaselineContexts => [.. CuratedContexts];

    public static string[] CuratedAllowedContracts => [.. AllAllowedContracts];

    /// <summary>Returns <see langword="true"/> only when <paramref name="contractFullName"/> is on the curated least-privilege allowlist.</summary>
    public static bool IsAllowedContract(string? contractFullName)
        => !string.IsNullOrWhiteSpace(contractFullName) && AllowedSet.Contains(contractFullName.Trim());

    /// <summary>
    /// Validates <paramref name="requestedContracts"/> fail-closed, returning a concrete normalized array.
    /// Throws <see cref="InvalidDataException"/> on blank, duplicate, or disallowed contracts; never silently widens or strips.
    /// </summary>
    public static string[] ValidateForManifest(string[]? requestedContracts)
    {
        if (requestedContracts is not { Length: > 0 })
        {
            return [];
        }

        var result = new string[requestedContracts.Length];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < requestedContracts.Length; i++)
        {
            var raw = requestedContracts[i];
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new InvalidDataException("Every allowed contract entry must be a non-empty contract name.");
            }

            var contract = raw.Trim();
            if (!seen.Add(contract))
            {
                throw new InvalidDataException($"Allowed contract '{contract}' is listed more than once.");
            }

            if (!IsAllowedContract(contract))
            {
                throw new InvalidDataException(
                    $"Contract '{contract}' is not permitted for custom specialist bots (fail-closed least-privilege policy).");
            }

            result[i] = contract;
        }

        return result;
    }
}
