using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

internal static class ToolApproval
{
    private static readonly TimeSpan ApprovalTimeout = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<string, byte> TrustedConversations = new(StringComparer.Ordinal);
    private static readonly string[] ReadOnlyShellPrefixes =
    [
        "git status", "git diff", "git log", "git show", "git branch",
        "dotnet --info", "dotnet --version", "dotnet --list-sdks", "dotnet --list-runtimes",
        "Airesoft.DisAsm", "dumpbin", "ilspycmd", "where ", "which ", "ls", "dir", "Get-ChildItem", "Get-Content"
    ];

    public static ISessionWriteTrustHook SessionWriteTrustHook { get; } = new ConversationSessionWriteTrustHook();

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
            _ = TrustedConversations.TryAdd(conversationKey.Trim(), 1);
        }
    }

    public static bool HasSessionTrust(string? conversationKey)
        => !string.IsNullOrWhiteSpace(conversationKey) && TrustedConversations.ContainsKey(conversationKey.Trim());

    public static void RevokeSessionTrust(string conversationKey)
    {
        if (!string.IsNullOrWhiteSpace(conversationKey))
        {
            _ = TrustedConversations.TryRemove(conversationKey.Trim(), out _);
        }
    }

    public static bool IsReadOnlyShellCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) { return false; }
        var trimmed = command.Trim();
        if (trimmed.Contains('>', StringComparison.Ordinal) || trimmed.Contains("&&", StringComparison.Ordinal) || trimmed.Contains(';', StringComparison.Ordinal) || trimmed.Contains('|', StringComparison.Ordinal))
        {
            return false;
        }

        return ReadOnlyShellPrefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public static bool RequiresTierTwoApproval(AIFunction function, AIFunctionArguments? arguments, string? conversationKey)
    {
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
        var plan = ConfirmationPlan.Ask(
            $"tier2:{Guid.NewGuid():N}"[..32], $"Approve {call.Name}?", ["Approve once", "Approve for session (this workspace)"],
            recommended: 0, body: BuildTierTwoSummary(call.Name, arguments), targetLabel: call.Name, kind: "tier2.write-exec", subject: call.Name);
        var clock = services?.GetService<TimeProvider>() ?? TimeProvider.System;
        using var timeoutCts = new CancellationTokenSource(ApprovalTimeout, clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var result = await confirmations.Confirm(plan, linkedCts.Token).ConfigureAwait(false);
        var approved = result is { Approved: true, Skipped: false, Outcome: ConfirmationOutcome.Approved, Approver.IsHuman: true };
        if (approved && result.SelectedOptionIndex == 1) { GrantSessionTrust(conversationKey); }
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

    private sealed class ConversationSessionWriteTrustHook : ISessionWriteTrustHook
    {
        public ValueTask<bool> IsSessionTrustedAsync(NeuronId storageNeuron, WritePlan plan, string conversationKey, CancellationToken ct = default)
            => ValueTask.FromResult(HasSessionTrust(conversationKey));
    }
}
