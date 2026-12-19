using System.Text.Json;
using DigitalBrain.Confirmation;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class RemotePcResourceNeuron
{
    public async Task<RemotePcShellOutcome> RunConsoleCommandAsync(
        string command,
        string? rootLabel = null,
        int timeoutSeconds = 60,
        string? machineId = null,
        string? approvedPlanId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var nodes = await Router.ListNodesAsync(Id.Brain, cancellationToken).ConfigureAwait(true);
        var target = nodes.FirstOrDefault(n =>
            n.IsEligibleForConsole
            && (string.IsNullOrWhiteSpace(machineId) || string.Equals(n.MachineId, machineId.Trim(), StringComparison.Ordinal)));
        if (target is null)
        {
            return new RemotePcShellOutcome(Status: "unavailable", Error: "No online connected PC with [PersonOnly] IConsole consent is available.");
        }

        var normalizedCommand = command.Trim();
        var normalizedRootLabel = string.IsNullOrWhiteSpace(rootLabel) ? null : rootLabel.Trim();
        if (string.IsNullOrWhiteSpace(approvedPlanId))
        {
            return await RequestConsoleApprovalAsync(target, normalizedCommand, normalizedRootLabel).ConfigureAwait(true);
        }

        return await ExecuteWithApprovalAsync(target, normalizedCommand, normalizedRootLabel, timeoutSeconds, approvedPlanId.Trim(), cancellationToken).ConfigureAwait(true);
    }

    private async Task<RemotePcShellOutcome> RequestConsoleApprovalAsync(
        ConnectedComputeNode target,
        string normalizedCommand,
        string? normalizedRootLabel)
    {
        var planId = $"pc-console-{Guid.NewGuid():N}"[..24];
        await Confirmations().Request(new ConfirmationPlan(
            planId,
            ConfirmationAction.Other,
            Destructive: true,
            $"Run shell command on {target.DeviceName}?",
            $"Command: {normalizedCommand}" + (normalizedRootLabel is null ? "" : $" (folder: {normalizedRootLabel})"),
            "Approve & run",
            "Deny",
            target.DeviceName)
        {
            RequiresPerson = true,
            Kind = "pc.console.person-only",
            Subject = BuildApprovalSubject(target.MachineId, normalizedCommand, normalizedRootLabel),
        }).ConfigureAwait(true);

        var existing = State.PendingPlans ?? [];
        var retained = existing.Length >= MaxStoredPlans ? existing[^(MaxStoredPlans - 1)..] : existing;
        var created = new PendingConsolePlan(planId, target.MachineId, normalizedCommand, normalizedRootLabel, Consumed: false, Context.Time.GetUtcNow());
        await Store(State with { PendingPlans = [.. retained, created] }).ConfigureAwait(true);
        return new RemotePcShellOutcome(Status: "approval_required", PlanId: planId, ExecutedByMachineId: target.MachineId);
    }

    private async Task<RemotePcShellOutcome> ExecuteWithApprovalAsync(
        ConnectedComputeNode target,
        string normalizedCommand,
        string? normalizedRootLabel,
        int timeoutSeconds,
        string planIdTrimmed,
        CancellationToken cancellationToken)
    {
        var plans = State.PendingPlans ?? [];
        var planIndex = Array.FindIndex(plans, p => string.Equals(p.PlanId, planIdTrimmed, StringComparison.Ordinal));
        if (ValidatePendingPlan(plans, planIndex, target, normalizedCommand, normalizedRootLabel, planIdTrimmed) is { } denial)
        {
            return denial;
        }

        var outcome = await Confirmations().Outcome(planIdTrimmed).ConfigureAwait(true);
        if (outcome is null)
        {
            return new RemotePcShellOutcome(Status: "approval_required", PlanId: planIdTrimmed, Error: "Waiting for [PersonOnly] approval.", ExecutedByMachineId: target.MachineId);
        }

        await MarkPlanConsumedAsync(plans, planIndex).ConfigureAwait(true);
        if (outcome.Outcome != ConfirmationOutcome.Approved)
        {
            return new RemotePcShellOutcome(Status: "denied", PlanId: planIdTrimmed, Error: "The person denied running this shell command on the PC.", ExecutedByMachineId: target.MachineId);
        }

        return await DispatchApprovedConsoleAsync(target, normalizedCommand, normalizedRootLabel, timeoutSeconds, planIdTrimmed, cancellationToken).ConfigureAwait(true);
    }

    private static RemotePcShellOutcome? ValidatePendingPlan(
        PendingConsolePlan[] plans,
        int planIndex,
        ConnectedComputeNode target,
        string normalizedCommand,
        string? normalizedRootLabel,
        string planIdTrimmed)
    {
        if (planIndex < 0)
        {
            return new RemotePcShellOutcome(Status: "denied", PlanId: planIdTrimmed, Error: "Approval plan was not issued by this brain for a PC console command.", ExecutedByMachineId: target.MachineId);
        }

        var plan = plans[planIndex];
        if (plan.Consumed)
        {
            return new RemotePcShellOutcome(Status: "denied", PlanId: planIdTrimmed, Error: "Approval plan has already been consumed; request a fresh [PersonOnly] approval.", ExecutedByMachineId: target.MachineId);
        }

        if (!string.Equals(plan.MachineId, target.MachineId, StringComparison.Ordinal)
            || !string.Equals(plan.Command, normalizedCommand, StringComparison.Ordinal)
            || !string.Equals(plan.RootLabel, normalizedRootLabel, StringComparison.OrdinalIgnoreCase))
        {
            return new RemotePcShellOutcome(Status: "denied", PlanId: planIdTrimmed, Error: "Approval plan does not match the requested machine, command, or folder root.", ExecutedByMachineId: target.MachineId);
        }

        return null;
    }

    private async Task MarkPlanConsumedAsync(PendingConsolePlan[] plans, int planIndex)
    {
        var updated = (PendingConsolePlan[])plans.Clone();
        updated[planIndex] = plans[planIndex] with { Consumed = true };
        await Store(State with { PendingPlans = updated }).ConfigureAwait(true);
    }

    private async Task<RemotePcShellOutcome> DispatchApprovedConsoleAsync(
        ConnectedComputeNode target,
        string normalizedCommand,
        string? normalizedRootLabel,
        int timeoutSeconds,
        string planIdTrimmed,
        CancellationToken cancellationToken)
    {
        var proof = LocalPcResourceExecutor.CreateApprovalProof(planIdTrimmed, Id.Brain.Value, target.MachineId, normalizedCommand, normalizedRootLabel);
        var payloadJson = JsonSerializer.Serialize(new ConsoleResourcePayload(normalizedCommand, normalizedRootLabel, ApprovalPlanId: planIdTrimmed), DeviceWireJson.Default.ConsoleResourcePayload);
        var response = await Router.TryExecuteAsync(
            ComputeLanes.Console,
            Id.Brain,
            new PcResourceRequest(NewJobId(), Id.Brain.Value, ClientComputeConsentPolicy.ConsoleCapability, "run", payloadJson, ApprovalToken: proof, TimeoutSeconds: timeoutSeconds),
            preferredMachineId: target.MachineId,
            ct: cancellationToken).ConfigureAwait(true);

        if (response is null)
        {
            return new RemotePcShellOutcome(Status: "unavailable", PlanId: planIdTrimmed, Error: $"Connected PC '{target.DeviceName}' went offline before executing the command.", ExecutedByMachineId: target.MachineId);
        }

        var consoleResult = string.IsNullOrWhiteSpace(response.ResultJson) ? null : JsonSerializer.Deserialize(response.ResultJson, DeviceWireJson.Default.ConsoleResourceResult);
        if (!response.Ok || !string.IsNullOrWhiteSpace(response.Error))
        {
            return new RemotePcShellOutcome("failed", planIdTrimmed, consoleResult?.ExitCode, consoleResult?.StandardOutput, consoleResult?.StandardError, response.Error ?? "Remote PC shell execution failed.", response.ExecutedByMachineId ?? target.MachineId);
        }

        return new RemotePcShellOutcome("completed", planIdTrimmed, consoleResult?.ExitCode ?? 0, consoleResult?.StandardOutput ?? string.Empty, consoleResult?.StandardError ?? string.Empty, ExecutedByMachineId: response.ExecutedByMachineId ?? target.MachineId);
    }
}
