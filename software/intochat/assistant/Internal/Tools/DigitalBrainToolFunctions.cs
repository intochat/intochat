using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(DigitalBrainContractSummary[]))]
internal sealed partial class AssistantToolsJsonContext : JsonSerializerContext;

internal sealed record DigitalBrainContractSummary(string Contract, string Alias, string Description);

internal static class DigitalBrainToolFunctions
{
    private static readonly JsonSerializerOptions SerializerOptions = AssistantToolsJsonContext.Default.Options;

    public static AIFunction CreateNeuronsSearch(ISoftwareContractDispatcher dispatcher)
        => AIFunctionFactory.Create(
            (string? query) =>
            {
                var contracts = dispatcher.ListContracts();
                var q = query?.Trim();
                var filtered = string.IsNullOrWhiteSpace(q)
                    ? contracts
                    : contracts.Where(c =>
                        c.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || c.ShortName.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || c.Alias.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();

                var summaries = filtered
                    .Take(25)
                    .Select(static c => new DigitalBrainContractSummary(c.FullName, c.Alias, c.DefaultNeuronType ?? c.ShortName))
                    .ToArray();
                return JsonSerializer.Serialize(summaries, AssistantToolsJsonContext.Default.DigitalBrainContractSummaryArray);
            },
            new AIFunctionFactoryOptions
            {
                Name = "brain_neurons_search",
                Description = "Search available DigitalBrain neuron contracts and aliases (e.g., IModelRegistry, IConversation, IModelProvisioner, IOrchestrator, ITasks, INotificationsInbox).",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateNeuronCall(ISoftwareContractDispatcher dispatcher, BrainId brain)
        => AIFunctionFactory.Create(
            async (string contract, string key, string method, string? argumentsJson, CancellationToken ct) =>
            {
                var result = await dispatcher.InvokeAsync(
                    new ContractInvocationRequest(
                        brain.Value,
                        contract.Trim(),
                        string.IsNullOrWhiteSpace(key) ? "default" : key.Trim(),
                        method.Trim(),
                        string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson),
                    ct);
                return result.Succeeded
                    ? (result.ResultJson ?? "{}")
                    : $"Error: {result.Error ?? "Neuron invocation failed."}";
            },
            new AIFunctionFactoryOptions
            {
                Name = "brain_neuron_call",
                Description = "Invoke a method on any authorized DigitalBrain neuron contract in this brain.",
                SerializerOptions = SerializerOptions,
            });

    public static AIFunction CreateOrchestrationActive(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                var orch = proxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index"));
                var runs = await orch.Active(ct);
                return runs.Length == 0
                    ? "No active orchestrations."
                    : string.Join("\n", runs.Select(static r => $"- {r.RunId}: [{r.Phase}] {r.Goal} (steps: {r.Steps.Length})"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "orchestration_active",
                Description = "List all currently active (non-terminal) DigitalBrain orchestrations and their phases.",
                SerializerOptions = SerializerOptions,
            });

    public static AITool CreateOrchestrationSteer(INeuronProxies proxies, BrainId brain)
    {
        var fn = AIFunctionFactory.Create(
            async (string runId, string action, string? note, CancellationToken ct) =>
            {
                var orch = proxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index"));
                var updated = await orch.Steer(runId.Trim(), new OrchestrationSteerRequest(action.Trim(), note), ct);
                return updated is null
                    ? $"Orchestration '{runId}' not found."
                    : $"Orchestration '{updated.RunId}' is now '{updated.Phase}'.";
            },
            new AIFunctionFactoryOptions
            {
                Name = "orchestration_steer",
                Description = "Steer an active DigitalBrain orchestration (pause, resume, cancel, or complete).",
                SerializerOptions = SerializerOptions,
            });
        return new ApprovalRequiredAIFunction(fn);
    }

    public static AIFunction CreateModelTransfersList(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (CancellationToken ct) =>
            {
                var prov = proxies.Get<IModelProvisioner>(new NeuronId(brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                var transfers = await prov.ListTransfersAsync(ct);
                return transfers.Length == 0
                    ? "No tracked model downloads or transfers."
                    : string.Join("\n", transfers.Select(static t =>
                        $"- {t.ModelId.Value}: {t.Phase} ({t.BytesReceived}/{t.TotalBytes} bytes{(string.IsNullOrWhiteSpace(t.Error) ? "" : $", error: {t.Error}")})"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "model_transfers_list",
                Description = "List all active, paused, ready, or failed on-device model downloads and transfers.",
                SerializerOptions = SerializerOptions,
            });

    public static AITool CreateModelTransferControl(INeuronProxies proxies, BrainId brain)
    {
        var fn = AIFunctionFactory.Create(
            async (string modelId, string action, CancellationToken ct) =>
            {
                var prov = proxies.Get<IModelProvisioner>(new NeuronId(brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                var id = new ModelId(modelId.Trim());
                switch (action.Trim().ToLowerInvariant())
                {
                    case "install":
                        var job = await prov.EnsureInstalledAsync(id, false, ct);
                        return $"Model '{id.Value}' queued ({job.State}).";
                    case "pause":
                        await prov.PauseAsync(id, ct);
                        return $"Model '{id.Value}' paused.";
                    case "resume":
                        await prov.ResumeAsync(id, ct);
                        return $"Model '{id.Value}' resumed.";
                    case "cancel":
                    case "uninstall":
                        await prov.UninstallAsync(id, ct);
                        return $"Model '{id.Value}' cancelled/removed.";
                    default:
                        return $"Unknown action '{action}'. Use install, pause, resume, or cancel.";
                }
            },
            new AIFunctionFactoryOptions
            {
                Name = "model_transfer_control",
                Description = "Install, pause, resume, or cancel an on-device model download.",
                SerializerOptions = SerializerOptions,
            });
        return new ApprovalRequiredAIFunction(fn);
    }

    public static AIFunction CreateNotificationsList(INeuronProxies proxies, BrainId brain)
        => AIFunctionFactory.Create(
            async (bool unreadOnly, CancellationToken ct) =>
            {
                var inbox = proxies.Get<INotificationsInbox>(INotificationsInbox.Key(brain.Value));
                var items = await inbox.ListAsync(20, unreadOnly, ct);
                return items.Length == 0
                    ? "No notifications."
                    : string.Join("\n", items.Take(20).Select(static n => $"- [{n.Category}] {n.Title}: {n.Body}"));
            },
            new AIFunctionFactoryOptions
            {
                Name = "notifications_list",
                Description = "List recent OS notifications for this brain (models, orchestrations, tasks, backups, calls).",
                SerializerOptions = SerializerOptions,
            });
}

internal sealed partial class RedactingTelemetryAIFunction(AIFunction inner, BrainId brain) : DelegatingAIFunction(inner)
{
    [GeneratedRegex(@"(?:sk-[A-Za-z0-9_\-]{16,}|ghp_[A-Za-z0-9]{20,}|Bearer\s+[A-Za-z0-9\-._~+/]+=*)", RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var result = await base.InvokeCoreAsync(arguments, cancellationToken);
        _ = brain;
        if (result is string s && !string.IsNullOrEmpty(s))
        {
            return SecretPattern().Replace(s, "[REDACTED]");
        }

        return result;
    }
}
