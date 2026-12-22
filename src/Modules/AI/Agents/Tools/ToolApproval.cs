using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolApproval
{
    private static readonly TimeSpan ApprovalTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionTrustTtl = TimeSpan.FromMinutes(30);
    private static readonly ConcurrentDictionary<string, DateTimeOffset> TrustedConversations = new(StringComparer.Ordinal);

    public static AITool WithApprovalIfNeeded(AIFunction tool, bool readOnly, bool requireApprovalForWrites)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return requireApprovalForWrites && !readOnly ? new ApprovalRequiredAIFunction(tool) : tool;
    }

    public static IReadOnlyList<AITool> Apply(IEnumerable<AIFunction> tools, Func<AIFunction, bool> requiresApproval)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(requiresApproval);
        return tools.Select<AIFunction, AITool>(tool => requiresApproval(tool) ? new ApprovalRequiredAIFunction(tool) : tool).ToArray();
    }

    public static IReadOnlyList<ToolApprovalRequestContent> ExtractRequests(IEnumerable<AIContent> contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return contents.OfType<ToolApprovalRequestContent>().ToArray();
    }

    public static ChatMessage CreateDecisionMessage(ToolApprovalRequestContent request, bool approved)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new ChatMessage(ChatRole.User, [request.CreateResponse(approved)]);
    }

    public static void GrantSessionTrust(string conversationKey)
    {
        if (!string.IsNullOrWhiteSpace(conversationKey))
        {
            TrustedConversations[conversationKey.Trim()] = DateTimeOffset.UtcNow.Add(SessionTrustTtl);
        }
    }

    public static bool HasSessionTrust(string? conversationKey)
    {
        if (string.IsNullOrWhiteSpace(conversationKey)) { return false; }
        var key = conversationKey.Trim();
        if (!TrustedConversations.TryGetValue(key, out var expiresAt)) { return false; }
        if (expiresAt > DateTimeOffset.UtcNow) { return true; }
        _ = TrustedConversations.TryRemove(key, out _);
        return false;
    }

    public static void RevokeSessionTrust(string conversationKey)
    {
        if (!string.IsNullOrWhiteSpace(conversationKey))
        {
            _ = TrustedConversations.TryRemove(conversationKey.Trim(), out _);
        }
    }

    public static bool IsReadOnlyShellCommand(string? command)
        => ToolApprovalGuards.IsReadOnlyShellCommand(command);

    public static string? EvaluateHardGuard(AIFunction function, AIFunctionArguments? arguments)
        => ToolApprovalGuards.EvaluateHardGuard(function.Name, ReadCommandArgument(arguments), ReadStringArgument(arguments, "path"));

    public static bool RequiresTierTwoApproval(AIFunction function, AIFunctionArguments? arguments, string? conversationKey)
    {
        if (EvaluateHardGuard(function, arguments) is not null) { return true; }
        if (HasSessionTrust(conversationKey)) { return false; }
        var name = function.Name;
        if (name is "fs_write" or "fs_edit") { return true; }
        if (name is "os_shell_run" or "windows_console_run")
        {
            return !IsReadOnlyShellCommand(ReadCommandArgument(arguments));
        }

        return false;
    }

    public static async Task<bool> TryAuthorizeTierTwoAsync(
        IServiceProvider? services, string brainId, string conversationKey, FunctionCallContent call, AIFunctionArguments? arguments, CancellationToken ct)
    {
        if (ResolveConfirmations(services, new BrainId(brainId)) is not { } confirmations) { return false; }
        var hardGuardReason = ToolApprovalGuards.EvaluateHardGuard(call.Name, ReadCommandArgument(arguments), ReadStringArgument(arguments, "path"));
        string[] options = hardGuardReason is not null
            ? ["Approve once"]
            : ["Approve once", "Approve for session (this workspace)"];
        var body = hardGuardReason is not null
            ? $"{BuildTierTwoSummary(call.Name, arguments)}\n\n[Hard Guard] {hardGuardReason}"
            : BuildTierTwoSummary(call.Name, arguments);
        var plan = ConfirmationPlan.Ask(
            $"tier2:{Guid.NewGuid():N}"[..32], $"Approve {call.Name}?", options,
            recommended: 0, body: body, targetLabel: call.Name, kind: "tier2.write-exec", subject: call.Name);
        var clock = services?.GetService<TimeProvider>() ?? TimeProvider.System;
        using var timeoutCts = new CancellationTokenSource(ApprovalTimeout, clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var result = await confirmations.Confirm(plan, linkedCts.Token).ConfigureAwait(false);
        var approved = result is { Approved: true, Skipped: false, Outcome: ConfirmationOutcome.Approved, Approver.IsHuman: true };
        if (approved && hardGuardReason is null && result.SelectedOptionIndex == 1) { GrantSessionTrust(conversationKey); }
        return approved;
    }

    private static string BuildTierTwoSummary(string toolName, AIFunctionArguments? arguments)
    {
        if (toolName is "os_shell_run" or "windows_console_run" && ReadCommandArgument(arguments) is { Length: > 0 } cmd)
        {
            return $"Execute shell command: `{cmd}`";
        }

        var path = ReadStringArgument(arguments, "path") ?? toolName;
        if (string.Equals(toolName, "fs_edit", StringComparison.Ordinal))
        {
            var oldText = ReadStringArgument(arguments, "oldText") ?? string.Empty;
            var newText = ReadStringArgument(arguments, "newText") ?? string.Empty;
            return $"Edit `{path}`:\n- {Truncate(oldText, 120)}\n+ {Truncate(newText, 120)}";
        }

        return $"Write file `{path}`";
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..max] + "...";

    private static string? ReadCommandArgument(AIFunctionArguments? arguments)
        => ReadStringArgument(arguments, "command");

    private static string? ReadStringArgument(AIFunctionArguments? arguments, string key)
    {
        if (arguments is null) { return null; }
        foreach (var entry in arguments)
        {
            if (!string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)) { continue; }
            return entry.Value switch
            {
                string s => s,
                JsonElement { ValueKind: JsonValueKind.String } el => el.GetString(),
                _ => entry.Value?.ToString(),
            };
        }

        return null;
    }

    private static IConfirmations? ResolveConfirmations(IServiceProvider? services, BrainId brain)
    {
        if (services?.GetService<IConfirmations>() is { } direct) { return direct; }
        var proxies = services?.GetService<INeuronProxies>();
        if (proxies is null) { return null; }
        try
        {
            var id = IConfirmationRequests.Of(brain);
            var policy = services?.GetService<ConfirmationPolicies>()?.For(brain.Value) ?? ConfirmationPolicy.DestructiveOnly;
            return new AwaitedConfirmations(proxies.Get<IConfirmationRequests>(id), proxies.Get<IConfirmationInbox>(id), policy, services?.GetService<ApprovalWaiters>(), services?.GetService<TimeProvider>());
        }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException) { return null; }
    }
}
