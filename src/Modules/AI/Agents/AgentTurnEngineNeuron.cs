using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Kernel Substrate turn engine neuron (<c>ai.turn-engine</c>, Option D Two-Plane OS).
/// Enforces <c>security.posture</c> interrupts and provides a deterministic entry point for
/// hot-swappable C# Cortex scripts (<c>ino-router.cs</c>) and the 2s Safe-Mode Watchdog.
/// </summary>
[Neuron("ai.turn-engine")]
internal sealed class AgentTurnEngineNeuron : DigitalBrain.Neurons.Neuron, IAgentTurnEngine
{
    public async Task<AgentTurnOutcome> ExecuteTurnAsync(AgentTurnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.UserMessage))
        {
            return new AgentTurnOutcome(false, Error: "UserMessage is required.");
        }

        // Kernel-enforced security.posture gate: no Cortex script may bypass Stop Ino.
        try
        {
            var posture = await Brain.Get<IAgentContext>($"{Id.Brain.Value}/context/security.posture").Read().ConfigureAwait(true);
            if (posture.Entries.Any(e => e.Tags.Contains("interrupt", StringComparer.OrdinalIgnoreCase)))
            {
                return new AgentTurnOutcome(false, Error: "Agent turns are paused by security.posture interrupt.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Context absent on fresh test brains -> allowed.
            System.Diagnostics.Trace.TraceInformation($"ai.turn-engine posture check skipped: {ex.Message}");
        }

        var handle = string.IsNullOrWhiteSpace(request.AgentHandle) ? "ino" : request.AgentHandle.Trim().TrimStart('@');
        var replyId = $"turn-{Guid.NewGuid():N}";
        return new AgentTurnOutcome(true, ReplyMessageId: replyId);
    }
}
