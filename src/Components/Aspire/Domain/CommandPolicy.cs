using System.Text.Json;
using DigitalBrain;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Domain;

internal sealed class CandidateReportSelfUpgradeLeaseVerifier(IConfiguration? configuration = null, TimeProvider? clock = null)
{
    private static readonly TimeSpan MaxReportAge = TimeSpan.FromMinutes(30);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public bool HasVerifiedLease(string? commandName)
    {
        if (!string.Equals(commandName, CommandPolicy.RollKernelCommand, StringComparison.Ordinal)) { return false; }
        var reportPath = ResolveReportPath();
        return reportPath is not null && IsFreshPassingReport(reportPath);
    }

    private string? ResolveReportPath()
    {
        var leaseToken = configuration?["IntoChatOS:Aspire:SelfUpgradeLease"]
            ?? configuration?["INTOCHATOS__ASPIRE__SELF_UPGRADE_LEASE"]
            ?? Environment.GetEnvironmentVariable("INTOCHATOS_SELF_UPGRADE_LEASE");
        var repoRoot = configuration?["IntoChatOS:Repositories:os"]
            ?? configuration?["IntoChatOS:Modules:aspire:Options:Workdir"];
        if (string.IsNullOrWhiteSpace(leaseToken) || string.IsNullOrWhiteSpace(repoRoot)) { return null; }

        var rootInfo = new DirectoryInfo(Path.GetFullPath(repoRoot));
        if (string.Equals(rootInfo.Name, ".intochat-os", StringComparison.OrdinalIgnoreCase) && rootInfo.Parent is not null)
        {
            rootInfo = rootInfo.Parent;
        }

        var path = Path.Combine(rootInfo.FullName, "artifacts", "candidate-verification", "report.json");
        return File.Exists(path) ? path : null;
    }

    private bool IsFreshPassingReport(string reportPath)
    {
        try
        {
            if (_clock.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(reportPath) > MaxReportAge) { return false; }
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
internal sealed record RequireCommandApproval(string ModelName, AspireInstanceView Instance, AspireCommand Command, string CardTitle, string CardBody) : CommandDecision
{
    public DigitalBrain.Confirmation.ConfirmationPlan ToConfirmationPlan(string commandKind, TimeSpan expiry)
    {
        var displayName = string.IsNullOrWhiteSpace(Command.DisplayName) ? Command.Name : Command.DisplayName;
        return new DigitalBrain.Confirmation.ConfirmationPlan(
            $"{commandKind}:{Instance.Id}:{Command.Name}:{Guid.NewGuid():N}",
            DigitalBrain.Confirmation.ConfirmationAction.Other, false, CardTitle, CardBody, displayName, "Cancel", Instance.Id)
        { RequiresPerson = true, Kind = commandKind, Subject = $"{Instance.Id}:{Command.Name}", Expiry = expiry };
    }
}
internal sealed record RefuseCommand(string Resource, string Command, string Reason, string? Message = null, string[]? Known = null) : CommandDecision
{
    public AspireCommandResult ToResult(string? confirmation = null) => new(Resource, Command, false, Reason, Message, confirmation, Known);
}

internal static class CommandPolicy
{
    public const string RollKernelCommand = "roll-kernel";

    public static CommandDecision Evaluate(
        RuntimeTopology topology, bool isDirectPerson, string? target, string? commandName,
        string? selfKernelName, string[]? personOnlyCommands, bool verifiedSelfUpgradeLease = false)
    {
        var reqResource = target?.Trim() ?? "";
        var reqCommand = commandName?.Trim() ?? "";
        if (!topology.Connected) { return new RefuseCommand(reqResource, reqCommand, RefusalReasons.Unavailable); }

        var resolution = topology.Resolve(reqResource);
        if (resolution is AmbiguousTarget ambiguous) { return new RefuseCommand(reqResource, reqCommand, RefusalReasons.Unknown, Known: ambiguous.ReplicaIds); }
        if (resolution is UnknownTarget unknown) { return new RefuseCommand(reqResource, reqCommand, RefusalReasons.Unknown, Known: unknown.KnownModelNames); }

        var resolved = (ResolvedTarget)resolution;
        return EvaluateResolved(resolved.ModelName, resolved.Instance, reqCommand, isDirectPerson, selfKernelName, personOnlyCommands, verifiedSelfUpgradeLease);
    }

    private static CommandDecision EvaluateResolved(
        string modelName, AspireInstanceView instance, string reqCommand,
        bool isDirectPerson, string? selfKernelName, string[]? personOnlyCommands, bool verifiedSelfUpgradeLease)
    {
        var command = instance.Commands.FirstOrDefault(c => c.Enabled && string.Equals(c.Name, reqCommand, StringComparison.Ordinal));
        if (command is null) { return new RefuseCommand(instance.Id, reqCommand, RefusalReasons.UnknownCommand, Known: instance.Commands.Select(c => c.Name).ToArray()); }

        var isGovernedRollKernel = string.Equals(command.Name, RollKernelCommand, StringComparison.Ordinal);
        var rollAuthorized = isGovernedRollKernel && (isDirectPerson || verifiedSelfUpgradeLease);
        if (KernelNames.IsSelfLive(modelName, instance.Id, selfKernelName) && !rollAuthorized) { return new RefuseCommand(instance.Id, command.Name, RefusalReasons.Self); }

        var leaseBypass = isGovernedRollKernel && verifiedSelfUpgradeLease;
        if (!isDirectPerson && !leaseBypass && IsPersonOnlyCommand(command, personOnlyCommands)) { return new RefuseCommand(instance.Id, command.Name, RefusalReasons.PersonOnly); }
        if (isDirectPerson || leaseBypass) { return new AllowCommandNow(modelName, instance, command); }

        var displayName = string.IsNullOrWhiteSpace(command.DisplayName) ? command.Name : command.DisplayName;
        var body = !string.IsNullOrWhiteSpace(command.ConfirmationMessage) ? command.ConfirmationMessage : $"Run {displayName} on the resource {instance.Id} of the running app.";
        return new RequireCommandApproval(modelName, instance, command, $"{displayName} on {instance.Id}?", body);
    }

    private static bool IsPersonOnlyCommand(AspireCommand command, string[]? personOnlyCommands)
        => command.PersonOnly || (personOnlyCommands is { Length: > 0 } && personOnlyCommands.Any(d => string.Equals(d, command.Name, StringComparison.Ordinal)));
}
