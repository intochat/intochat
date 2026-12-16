using System.Text.Json;
using DigitalBrain;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Domain;

internal interface ISelfUpgradeLeaseVerifier
{
    bool HasVerifiedLease(BrainId brainId, string? target, string? commandName);
}

internal sealed class CandidateReportSelfUpgradeLeaseVerifier(IConfiguration? configuration = null, TimeProvider? clock = null)
    : ISelfUpgradeLeaseVerifier
{
    private static readonly TimeSpan MaxReportAge = TimeSpan.FromMinutes(30);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public bool HasVerifiedLease(BrainId brainId, string? target, string? commandName)
    {
        if (!string.Equals(commandName, CommandPolicy.RollKernelCommand, StringComparison.Ordinal))
        {
            return false;
        }

        var leaseToken = configuration?["IntoChatOS:Aspire:SelfUpgradeLease"]
            ?? configuration?["INTOCHATOS__ASPIRE__SELF_UPGRADE_LEASE"]
            ?? Environment.GetEnvironmentVariable("INTOCHATOS_SELF_UPGRADE_LEASE");
        if (string.IsNullOrWhiteSpace(leaseToken))
        {
            return false;
        }

        var repoRoot = configuration?["IntoChatOS:Repositories:os"]
            ?? configuration?["IntoChatOS:Modules:aspire:Options:Workdir"];
        if (string.IsNullOrWhiteSpace(repoRoot))
        {
            return false;
        }

        // If Workdir points to .intochat-os, resolve parent repo root.
        var rootInfo = new DirectoryInfo(Path.GetFullPath(repoRoot));
        if (string.Equals(rootInfo.Name, ".intochat-os", StringComparison.OrdinalIgnoreCase) && rootInfo.Parent is not null)
        {
            rootInfo = rootInfo.Parent;
        }

        var reportPath = Path.Combine(rootInfo.FullName, "artifacts", "candidate-verification", "report.json");
        if (!File.Exists(reportPath))
        {
            return false;
        }

        try
        {
            var lastWrite = File.GetLastWriteTimeUtc(reportPath);
            if (_clock.GetUtcNow().UtcDateTime - lastWrite > MaxReportAge)
            {
                return false;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(reportPath));
            var root = doc.RootElement;
            var passed = root.TryGetProperty("passed", out var p) && p.ValueKind == JsonValueKind.True;
            var candidateScore = root.TryGetProperty("candidateScore", out var cs) && cs.TryGetInt32(out var csv) ? csv : -1;
            var baselineScore = root.TryGetProperty("baselineScore", out var bs) && bs.TryGetInt32(out var bsv) ? bsv : 0;
            return passed && candidateScore >= baselineScore;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }
}

internal static class RefusalReasons
{
    public const string Unavailable = "unavailable";
    public const string Unknown = "unknown";
    public const string UnknownCommand = "unknown-command";
    public const string Self = "self";
    public const string PersonOnly = "person-only";
    public const string Pending = "pending";
    public const string Declined = "declined";
    public const string Failed = "failed";
}

internal abstract record CommandDecision;

internal sealed record AllowCommandNow(string ModelName, AspireInstanceView Instance, AspireCommand Command) : CommandDecision;

internal sealed record RequireCommandApproval(
    string ModelName,
    AspireInstanceView Instance,
    AspireCommand Command,
    string CardTitle,
    string CardBody) : CommandDecision;

internal sealed record RefuseCommand(
    string Resource,
    string Command,
    string Reason,
    string? Message = null,
    string[]? Known = null) : CommandDecision
{
    public AspireCommandResult ToResult(string? confirmation = null)
        => new(Resource, Command, false, Reason, Message, confirmation, Known);
}

// Pure stateless domain policy for executing commands on live resources.
// Called identically on initial Execute and on confirmation approval so rules never drift.
internal static class CommandPolicy
{
    public const string RollKernelCommand = "roll-kernel";

    public static CommandDecision Evaluate(
        RuntimeTopology topology,
        bool isDirectPerson,
        string? target,
        string? commandName,
        string? selfKernelName,
        string[]? personOnlyCommands,
        bool verifiedSelfUpgradeLease = false)
    {
        var requestedResource = target?.Trim() ?? "";
        var requestedCommand = commandName?.Trim() ?? "";

        // 1. Bridge connectivity
        if (!topology.Connected)
        {
            return new RefuseCommand(requestedResource, requestedCommand, RefusalReasons.Unavailable);
        }

        // 2. Target resolution (instance id or single-instance model name)
        var resolution = topology.Resolve(requestedResource);
        if (resolution is AmbiguousTarget ambiguous)
        {
            return new RefuseCommand(requestedResource, requestedCommand, RefusalReasons.Unknown, Known: ambiguous.ReplicaIds);
        }
        if (resolution is UnknownTarget unknown)
        {
            return new RefuseCommand(requestedResource, requestedCommand, RefusalReasons.Unknown, Known: unknown.KnownModelNames);
        }

        var resolved = (ResolvedTarget)resolution;
        var instance = resolved.Instance;

        // 3. Command must be listed on this instance and enabled
        var command = instance.Commands.FirstOrDefault(c =>
            c.Enabled && string.Equals(c.Name, requestedCommand, StringComparison.Ordinal));
        if (command is null)
        {
            var available = instance.Commands.Select(c => c.Name).ToArray();
            return new RefuseCommand(instance.Id, requestedCommand, RefusalReasons.UnknownCommand, Known: available);
        }

        // 4. Kernel self-protection (every replica, front, rebuilder).
        // Governed roll-kernel is permitted ONLY for direct person callers or a verified self-upgrade lease;
        // all other commands on live kernel/gateway/rebuilder resources remain strictly refused with RefusalReasons.Self.
        var isGovernedRollKernel = string.Equals(command.Name, RollKernelCommand, StringComparison.Ordinal);
        var rollKernelAuthorized = isGovernedRollKernel && (isDirectPerson || verifiedSelfUpgradeLease);
        if (KernelNames.IsSelfLive(resolved.ModelName, instance.Id, selfKernelName) && !rollKernelAuthorized)
        {
            return new RefuseCommand(instance.Id, command.Name, RefusalReasons.Self);
        }

        // 5. Person-only deny-list for non-person callers (from resource governance annotation or configured deny-list)
        if (!isDirectPerson
            && !(isGovernedRollKernel && verifiedSelfUpgradeLease)
            && (command.PersonOnly
                || (personOnlyCommands is { Length: > 0 }
                    && personOnlyCommands.Any(denied => string.Equals(denied, command.Name, StringComparison.Ordinal)))))
        {
            return new RefuseCommand(instance.Id, command.Name, RefusalReasons.PersonOnly);
        }

        // 6. Direct person or verified roll-kernel self-upgrade lease runs immediately
        if (isDirectPerson || (isGovernedRollKernel && verifiedSelfUpgradeLease))
        {
            return new AllowCommandNow(resolved.ModelName, instance, command);
        }

        // 7. Non-person requires explicit person approval
        var displayName = string.IsNullOrWhiteSpace(command.DisplayName) ? command.Name : command.DisplayName;
        var title = $"{displayName} on {instance.Id}?";
        var body = !string.IsNullOrWhiteSpace(command.ConfirmationMessage)
            ? command.ConfirmationMessage
            : $"Run {displayName} on the resource {instance.Id} of the running app.";
        return new RequireCommandApproval(resolved.ModelName, instance, command, title, body);
    }
}
