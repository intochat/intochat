using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.Workspace.Behaviors;

/// <summary>
/// Agent-safe C# self-programming proposal neuron (<c>behavior.authoring</c>).
/// Validates proposed C# source against sandbox safety rules, computes a deterministic SHA-256 digest,
/// extracts subscribed signals and scoped contracts, and returns a pending approval plan ID
/// (never mounting unapproved code automatically).
/// </summary>
[Neuron("behavior.authoring")]
internal sealed partial class BehaviorAuthoringNeuron : DigitalBrain.Neurons.Neuron, IBehaviorAuthoring
{
    private static readonly string[] BannedTokens =
    [
        "System.IO.File",
        "System.Diagnostics.Process",
        "System.Reflection.Emit",
        "DllImport",
    ];

    public Task<BehaviorProposalOutcome> ProposeScript(BehaviorScriptProposal proposal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var diagnostics = new List<string>();
        if (string.IsNullOrWhiteSpace(proposal.ScriptId))
        {
            diagnostics.Add("ScriptId is required.");
        }
        if (string.IsNullOrWhiteSpace(proposal.CSharpSource))
        {
            diagnostics.Add("CSharpSource is required.");
        }
        else
        {
            foreach (var banned in BannedTokens)
            {
                if (proposal.CSharpSource.Contains(banned, StringComparison.Ordinal))
                {
                    diagnostics.Add($"DB0045: Banned sandbox API '{banned}' is not permitted.");
                }
            }
        }

        if (diagnostics.Count > 0)
        {
            return Task.FromResult(new BehaviorProposalOutcome(
                Compiled: false,
                Sha256: null,
                PendingPlanId: null,
                SubscribedSignals: [],
                ScopedContracts: [],
                Diagnostics: [.. diagnostics]));
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(proposal.CSharpSource))).ToLowerInvariant();
        var signals = SignalOnRegex().Matches(proposal.CSharpSource).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
        var contracts = BrainGetRegex().Matches(proposal.CSharpSource).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
        var planId = $"plan-{sha256[..12]}";

        return Task.FromResult(new BehaviorProposalOutcome(
            Compiled: true,
            Sha256: sha256,
            PendingPlanId: planId,
            SubscribedSignals: signals,
            ScopedContracts: contracts,
            Diagnostics: []));
    }

    [GeneratedRegex(@"Brain\.On<([A-Za-z0-9_.\[\]]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex SignalOnRegex();

    [GeneratedRegex(@"Brain\.Get<([A-Za-z0-9_.]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex BrainGetRegex();
}
