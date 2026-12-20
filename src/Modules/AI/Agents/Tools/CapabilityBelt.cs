using System.Collections.Immutable;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// Immutable DDD Value Object representing the active capability tool belt for a single turn,
/// paired with the deferred catalog that can be widened via copy-on-write discovery.
/// </summary>
internal sealed record CapabilityBelt(
    ImmutableArray<AITool> ActiveTools,
    ImmutableDictionary<string, AIFunction> DeferredCatalog,
    int MaxActiveSlots = ToolBelt.DefaultMaxActiveTools)
{
    public static CapabilityBelt Select(
        IReadOnlyList<AIFunction> routableCatalog,
        string userIntent,
        string? conversationKey,
        SystemOneHint? fastPath,
        string[]? preferredToolNames,
        bool requireApprovalForWrites,
        int maxSlots = ToolBelt.DefaultMaxActiveTools,
        IReadOnlyList<AITool>? pinnedTools = null)
    {
        ArgumentNullException.ThrowIfNull(routableCatalog);
        var cap = Math.Max(1, maxSlots);
        var sticky = ToolBelt.ReadSticky(conversationKey);
        var mergedSeed = (preferredToolNames ?? []).Concat(sticky).Distinct(StringComparer.Ordinal).ToArray();
        var effectivePreferred = mergedSeed.Length > 0 ? mergedSeed : null;

        var selectedFunctions = AgentToolSet.SelectInitial(
            routableCatalog,
            userIntent,
            fastPath,
            hasMetaDiscovery: routableCatalog.Count > cap,
            effectivePreferred,
            cap);

        var activeList = new List<AITool>(cap + 4);
        var activeNames = new HashSet<string>(StringComparer.Ordinal);
        if (pinnedTools is { Count: > 0 })
        {
            foreach (var pinned in pinnedTools)
            {
                if (pinned is not AIFunction fn || activeNames.Add(fn.Name))
                {
                    activeList.Add(pinned);
                }
            }
        }

        foreach (var fn in selectedFunctions)
        {
            if (activeNames.Add(fn.Name))
            {
                var readOnly = (fn as ContractTool)?.Schema.ReadOnly ?? false;
                activeList.Add(ToolApproval.WithApprovalIfNeeded(fn, readOnly, requireApprovalForWrites));
            }
        }

        ToolBelt.EnforceCap(activeList, conversationKey, fastPath, effectivePreferred, cap);
        var finalActiveNames = activeList.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var deferred = ImmutableDictionary.CreateBuilder<string, AIFunction>(StringComparer.Ordinal);
        foreach (var candidate in routableCatalog)
        {
            if (!finalActiveNames.Contains(candidate.Name) && !deferred.ContainsKey(candidate.Name))
            {
                deferred[candidate.Name] = candidate;
            }
        }

        return new CapabilityBelt([.. activeList], deferred.ToImmutable(), cap);
    }

    public CapabilityBelt Promote(IEnumerable<string> toolNames, bool requireApprovalForWrites = false)
    {
        ArgumentNullException.ThrowIfNull(toolNames);
        var activeBuilder = ActiveTools.ToBuilder();
        var deferredBuilder = DeferredCatalog.ToBuilder();
        var activeNames = ActiveTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        var changed = false;

        foreach (var name in toolNames)
        {
            if (string.IsNullOrWhiteSpace(name) || !deferredBuilder.TryGetValue(name, out var fn))
            {
                continue;
            }

            deferredBuilder.Remove(name);
            if (activeNames.Add(fn.Name))
            {
                var readOnly = (fn as ContractTool)?.Schema.ReadOnly ?? false;
                activeBuilder.Add(ToolApproval.WithApprovalIfNeeded(fn, readOnly, requireApprovalForWrites));
                changed = true;
            }
        }

        return changed
            ? new CapabilityBelt(activeBuilder.ToImmutable(), deferredBuilder.ToImmutable(), MaxActiveSlots)
            : this;
    }
}

internal sealed class CapabilityBeltContextProvider(
    List<AITool> activeTools,
    string? runtimeInstructions = null,
    IReadOnlyList<ChatMessage>? contextMessages = null) : AIContextProvider
{
    public IReadOnlyList<AITool> ActiveTools => activeTools;

    protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
        => new(new AIContext
        {
            Instructions = runtimeInstructions,
            Messages = contextMessages,
            Tools = activeTools.Count > 0 ? [.. activeTools] : null,
        });
}
