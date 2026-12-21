using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Confirmation;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using IntoChat.OS.Modules.Microsoft.Windows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed record RootConsentDecision(
    bool Granted,
    bool HardDenied,
    string RequestedPath,
    string FolderRoot,
    int? SelectedOptionIndex,
    string? SelectedOption,
    bool IsMutating);

internal static partial class RootConsentElevation
{
    private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromMinutes(5);
    private static readonly string[] PathArgumentKeys = ["path", "root", "workingDirectory", "folder", "directory"];

    [GeneratedRegex("""["'](?<p>(?:[A-Za-z]:\\|/)[^"']+)["']|(?<p>(?:[A-Za-z]:\\|/)[^\s"']+)""", RegexOptions.CultureInvariant)]
    private static partial Regex RootedCommandPathRx();

    public static bool IsConfinementDenied(Exception? error)
    {
        for (var (current, depth) = (error, 0); current is not null && depth < 8; depth++)
        {
            if (current is ConfinementDenied || string.Equals(current.Message, ConfinementDenied.FixedMessage, StringComparison.Ordinal)) { return true; }
            if (current is AggregateException agg && agg.Flatten().InnerExceptions.Any(IsConfinementDenied)) { return true; }
            current = current is TargetInvocationException tie ? tie.InnerException : current.InnerException;
        }
        return false;
    }

    public static ConfirmationPlan BuildApprovalCard(string planId, string targetPath, string toolName)
        => ConfirmationPlan.AskFolderRootConsent(planId, targetPath, toolName, allowReadOnlyOnce: !IsMutatingTool(toolName));

    public static async Task<RootConsentDecision?> TryRequestRootConsentAsync(
        IServiceProvider? services, string brainId, FunctionCallContent call, AIFunctionArguments arguments, CancellationToken ct)
    {
        var requestedPath = ExtractRequestedPath(call.Name, arguments);
        if (string.IsNullOrWhiteSpace(requestedPath) || !Path.IsPathRooted(requestedPath) || SafeNormalize(requestedPath) is not { } normalized) { return null; }
        var isMutating = IsMutatingTool(call.Name);
        if (IsHardDeniedPath(normalized, services)) { return new RootConsentDecision(false, true, normalized, normalized, null, null, isMutating); }

        var folderRoot = ResolveFolderRoot(normalized);
        var confirmations = ResolveConfirmations(services, new BrainId(brainId));
        if (confirmations is null) { return new RootConsentDecision(false, false, normalized, folderRoot, null, null, isMutating); }

        var clock = services?.GetService<TimeProvider>() ?? TimeProvider.System;
        using var timeoutCts = new CancellationTokenSource(ConfirmationTimeout, clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var result = await confirmations.Confirm(BuildApprovalCard($"grant-root:{Guid.NewGuid():N}"[..32], folderRoot, call.Name), linkedCts.Token).ConfigureAwait(false);
        var isReadOnlyChoice = string.Equals(result.SelectedOption, "Allow once (read-only)", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(result.SelectedOption) && result.SelectedOptionIndex == 0 && !isMutating);
        var approved = result is { Approved: true, Skipped: false, Outcome: ConfirmationOutcome.Approved, Approver.IsHuman: true }
            && !(isMutating && isReadOnlyChoice);
        return new RootConsentDecision(approved, false, normalized, folderRoot, result.SelectedOptionIndex, result.SelectedOption, isMutating);
    }

    public static async Task<(object? Result, string Serialized, System.Runtime.ExceptionServices.ExceptionDispatchInfo? Fault)> ExecuteWithRootConsentAsync(
        FunctionInvocationContext context, FunctionCallContent call, TurnPlan effectivePlan, EdgeAuthority? edge,
        bool sensitiveTelemetry, IServiceProvider? services, Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync, CancellationToken invCt)
    {
        var (result, serialized, fault) = await AgentToolCallMiddleware.ExecuteToolCallAsync(context, call, sensitiveTelemetry, invCt).ConfigureAwait(false);
        if (fault is null || !IsConfinementDenied(fault.SourceException)) { return (result, serialized, fault); }

        var decision = await TryRequestRootConsentAsync(services, effectivePlan.ScopeId, call, context.Arguments, invCt).ConfigureAwait(false);
        if (decision is { Granted: true })
        {
            var resumed = await ResumeWithGrantedRootAsync(services, edge, effectivePlan.ScopeId, effectivePlan.Conversation, decision, context, call, sensitiveTelemetry, invCt).ConfigureAwait(false);
            if (resumed.Fault is null || !IsConfinementDenied(resumed.Fault.SourceException)) { return resumed; }
        }

        return await BuildDeniedResponseAsync(call, decision is { HardDenied: true }, emitAckAsync, invCt).ConfigureAwait(false);
    }

    private static async Task<(object? Result, string Serialized, System.Runtime.ExceptionServices.ExceptionDispatchInfo? Fault)> BuildDeniedResponseAsync(
        FunctionCallContent call, bool hardDenied, Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync, CancellationToken invCt)
    {
        var code = hardDenied ? "hard_deny" : "confinement_denied";
        var msg = hardDenied ? "That system or protected location cannot be granted." : ConfinementDenied.FixedMessage;
        var payload = new Dictionary<string, object?> { ["isError"] = true, ["code"] = code, ["tool"] = call.Name, ["message"] = msg };
        var json = ToolJson.Serialize(payload);
        await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, json), invCt).ConfigureAwait(false);
        return (payload, json, null);
    }

    public static async Task<(object? Result, string Serialized, System.Runtime.ExceptionServices.ExceptionDispatchInfo? Fault)> ResumeWithGrantedRootAsync(
        IServiceProvider? services, EdgeAuthority? edge, string brainId, string conversation, RootConsentDecision decision,
        FunctionInvocationContext context, FunctionCallContent call, bool sensitiveTelemetry, CancellationToken invCt)
    {
        var brain = new BrainId(brainId);
        await ApplyGrantedRootLeaseAsync(services, edge, brain, conversation, decision, invCt).ConfigureAwait(false);
        services?.GetService<IToolEnvironmentProbe>()?.InvalidateCache(brain.Value);
        return await AgentToolCallMiddleware.ExecuteToolCallAsync(context, call, sensitiveTelemetry, invCt).ConfigureAwait(false);
    }

    private static async Task ApplyGrantedRootLeaseAsync(
        IServiceProvider? services, EdgeAuthority? edge, BrainId brain, string conversation, RootConsentDecision decision, CancellationToken ct)
    {
        var lease = services?.GetService<ISessionRootLease>();
        using var kernelScope = edge?.EnterKernel(brain);
        if (IsReadOnlyOnceChoice(decision))
        {
            if (lease is not null) { await lease.GrantOnceAsync(brain.Value, conversation, decision.RequestedPath, ct).ConfigureAwait(false); }
            return;
        }
        if (IsAlwaysAllowChoice(decision))
        {
            await TryAllowPersistentWindowsRootAsync(services, brain, decision.FolderRoot).ConfigureAwait(false);
        }
        if (lease is not null) { await lease.GrantSessionAsync(brain.Value, conversation, decision.FolderRoot, ct).ConfigureAwait(false); }
    }

    private static bool IsMutatingTool(string toolName)
        => toolName is "fs_write" or "fs_edit" or "os_shell_run" or "windows_console_run";

    private static bool IsReadOnlyOnceChoice(RootConsentDecision decision)
        => !decision.IsMutating && (string.Equals(decision.SelectedOption, "Allow once (read-only)", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(decision.SelectedOption) && decision.SelectedOptionIndex == 0));

    private static bool IsAlwaysAllowChoice(RootConsentDecision decision)
        => string.Equals(decision.SelectedOption, "Always allow this folder", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(decision.SelectedOption) && decision.SelectedOptionIndex == 2);

    private static async Task TryAllowPersistentWindowsRootAsync(IServiceProvider? services, BrainId brain, string folderRoot)
    {
        if (services is null || !Directory.Exists(folderRoot)) { return; }
        var proxies = services.GetService<INeuronProxies>();
        var machine = services.GetService<MachineId>();
        if (proxies is null || machine is null) { return; }
        try
        {
            var connectionKey = ConnectionKeys.For(brain.Value, "windows", machine.Value);
            await proxies.Get<IWindows>(new NeuronId(brain, "windows", connectionKey)).AllowRoot(folderRoot).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException or NotSupportedException)
        {
            Trace.TraceInformation($"Persistent Windows AllowRoot skipped: {ex.Message}");
        }
    }

    internal static bool IsHardDeniedPath(string fullPath, IServiceProvider? services = null)
    {
        if (SafeNormalize(fullPath) is not { } normalized) { return true; }
        var flavor = PathConfinement.Current;
        var (osStateDir, secretsDir, extraRoot) = ResolveProtectedDirs(services);
        if (HardDenyList.For(flavor, osStateDir, secretsDir).Select(SafeNormalize).Any(d => d is not null && PathConfinement.IsInside(normalized, d, flavor))
            || (SafeNormalize(extraRoot) is { } sov && PathConfinement.IsInside(normalized, sov, flavor)))
        {
            return true;
        }
        var parts = normalized.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return parts.Select(p => flavor == PathFlavor.Windows ? p.TrimEnd(' ', '.') : p)
            .Any(clean => HardDenyList.Segments.Any(seg => string.Equals(seg, clean, StringComparison.OrdinalIgnoreCase)));
    }

    private static (string? OsStateDir, string? SecretsDir, string? ExtraRoot) ResolveProtectedDirs(IServiceProvider? services)
    {
        var stateHome = services?.GetService<StateHome>();
        var sovereignHome = services?.GetService<SovereignHome>();
        var osState = stateHome is { IsInMemory: false, State.Length: > 0 } ? stateHome.State : null;
        var secrets = stateHome is { IsInMemory: false, Secrets.Length: > 0 } ? stateHome.Secrets : null;
        var sovRoot = sovereignHome is { IsInMemory: false, RootPath.Length: > 0 } ? sovereignHome.RootPath : null;
        if (sovRoot is not null)
        {
            osState ??= sovRoot;
            secrets ??= Path.Combine(sovRoot, "secrets");
        }
        return (osState, secrets, sovRoot);
    }

    internal static string? ExtractRequestedPath(string toolName, AIFunctionArguments? arguments)
    {
        if (arguments is null) { return null; }
        foreach (var key in PathArgumentKeys) { if (TryReadStringArg(arguments, key, out var value)) { return value; } }
        if ((toolName.Contains("shell", StringComparison.OrdinalIgnoreCase) || toolName.Contains("console", StringComparison.OrdinalIgnoreCase))
            && TryReadStringArg(arguments, "command", out var cmd))
        {
            var match = RootedCommandPathRx().Match(cmd);
            if (match.Success && match.Groups["p"].Value is { Length: > 0 } extracted) { return extracted; }
        }
        return null;
    }

    private static bool TryReadStringArg(AIFunctionArguments arguments, string key, out string value)
    {
        value = string.Empty;
        foreach (var entry in arguments)
        {
            if (!string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)) { continue; }
            var candidate = entry.Value switch { string s => s, JsonElement { ValueKind: JsonValueKind.String } el => el.GetString(), _ => entry.Value?.ToString() };
            if (!string.IsNullOrWhiteSpace(candidate)) { value = candidate.Trim(); return true; }
        }
        return false;
    }

    private static IConfirmations? ResolveConfirmations(IServiceProvider? services, BrainId brain)
    {
        if (services?.GetService<IConfirmations>() is { } direct) { return direct; }
        if (services?.GetService<INeuronProxies>() is not { } proxies) { return null; }
        try
        {
            var id = IConfirmationRequests.Of(brain);
            var policy = services?.GetService<ConfirmationPolicies>()?.For(brain.Value) ?? ConfirmationPolicy.DestructiveOnly;
            return new AwaitedConfirmations(proxies.Get<IConfirmationRequests>(id), proxies.Get<IConfirmationInbox>(id), policy, services?.GetService<ApprovalWaiters>(), services?.GetService<TimeProvider>());
        }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException) { return null; }
    }

    private static string ResolveFolderRoot(string normalized)
        => Directory.Exists(normalized) ? normalized
            : File.Exists(normalized) || Path.HasExtension(normalized) ? (Path.GetDirectoryName(normalized) ?? normalized)
            : Path.GetDirectoryName(normalized) is { Length: > 0 } p && Directory.Exists(p) ? p : normalized;

    private static string? SafeNormalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) { return null; }
        try { return PathConfinement.Normalize(path); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException) { return null; }
    }
}
