using System.Collections.Concurrent;
using IntoChat.Confirmation;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Agents.Tools;

internal static class ToolApproval
{
    private static readonly TimeSpan ApprovalTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionTrustTtl = TimeSpan.FromMinutes(30);
    private static readonly ConcurrentDictionary<string, DateTimeOffset> TrustedConversations = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> AlwaysAllowedTools = new(StringComparer.OrdinalIgnoreCase);

    public static readonly string[] ThreeApprovalOptions = ["Allow once", "Allow session", "Always allow"];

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

    public static void GrantSessionTrust(string conversationKey, TimeProvider? timeProvider = null)
    {
        if (!string.IsNullOrWhiteSpace(conversationKey))
        {
            var clock = timeProvider ?? TimeProvider.System;
            TrustedConversations[conversationKey.Trim()] = clock.GetUtcNow().Add(SessionTrustTtl);
        }
    }

    public static bool HasSessionTrust(string? conversationKey, TimeProvider? timeProvider = null)
    {
        if (string.IsNullOrWhiteSpace(conversationKey)) { return false; }
        var key = conversationKey.Trim();
        if (!TrustedConversations.TryGetValue(key, out var expiresAt)) { return false; }
        var clock = timeProvider ?? TimeProvider.System;
        if (expiresAt > clock.GetUtcNow()) { return true; }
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

    public static void GrantAlwaysAllow(string conversationKey, string toolName)
    {
        if (TryBuildAlwaysAllowKey(conversationKey, toolName, out var key))
        {
            AlwaysAllowedTools[key] = 1;
        }
    }

    public static bool HasAlwaysAllow(string? conversationKey, string? toolName)
        => TryBuildAlwaysAllowKey(conversationKey, toolName, out var key) && AlwaysAllowedTools.ContainsKey(key);

    public static void RevokeAlwaysAllow(string conversationKey, string toolName)
    {
        if (TryBuildAlwaysAllowKey(conversationKey, toolName, out var key))
        {
            _ = AlwaysAllowedTools.TryRemove(key, out _);
        }
    }

    private static bool TryBuildAlwaysAllowKey(string? conversationKey, string? toolName, out string key)
    {
        if (string.IsNullOrWhiteSpace(conversationKey) || string.IsNullOrWhiteSpace(toolName))
        {
            key = string.Empty;
            return false;
        }

        key = $"{conversationKey.Trim()}::{toolName.Trim()}";
        return true;
    }

    public static bool IsReadOnlyShellCommand(string? command)
        => ToolApprovalGuards.IsReadOnlyShellCommand(command);

    public static string? EvaluateHardGuard(AIFunction function, AIFunctionArguments? arguments)
        => ToolApprovalGuards.EvaluateHardGuard(function.Name, ReadCommandArgument(arguments), ReadStringArgument(arguments, "path"));

    public static bool RequiresTierTwoApproval(AIFunction function, AIFunctionArguments? arguments, string? conversationKey, TimeProvider? timeProvider = null)
    {
        if (EvaluateHardGuard(function, arguments) is not null) { return true; }
        if (HasAlwaysAllow(conversationKey, function.Name) || HasSessionTrust(conversationKey, timeProvider)) { return false; }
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
        if (ResolveConfirmations(services, new BrainId(brainId)) is not { } confirmations || services?.GetService<IBrain>() is not { } brain) { return false; }
        var hardGuardReason = ToolApprovalGuards.EvaluateHardGuard(call.Name, ReadCommandArgument(arguments), ReadStringArgument(arguments, "path"));
        string[] options = hardGuardReason is not null
            ? ["Allow once"]
            : ThreeApprovalOptions;
        var body = hardGuardReason is not null
            ? $"{BuildTierTwoSummary(call.Name, arguments)}\n\n[Hard Guard] {hardGuardReason}"
            : BuildTierTwoSummary(call.Name, arguments);
        var plan = new ConfirmationRequest($"tier2:{Guid.NewGuid():N}"[..32], $"Approve {call.Name}?", body, call.Name, options, RecommendedOption: 0);
        var clock = services?.GetService<TimeProvider>() ?? TimeProvider.System;
        using var timeoutCts = new CancellationTokenSource(ApprovalTimeout, clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var result = await ConfirmationAwaiter.ConfirmAsync(brain, confirmations, plan, linkedCts.Token).ConfigureAwait(false);
        var approved = result.Approved;
        if (approved && hardGuardReason is null)
        {
            if (result.SelectedOption == 1) { GrantSessionTrust(conversationKey, clock); }
            else if (result.SelectedOption == 2) { GrantAlwaysAllow(conversationKey, call.Name); }
        }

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
        try { return proxies.Get<IConfirmations>(IConfirmations.Of(brain)); }
        catch (Exception ex) when (ex is InvalidOperationException or IntoChat.Invocation.BindingException) { return null; }
    }
}
