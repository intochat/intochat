using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class AgentAskDirectHelper
{
    public static async Task<(string Answer, string? ModelId)> AnswerDirectAsync(
        IServiceProvider? services,
        IModelInference? inference,
        IBrain brain,
        INeuronContext context,
        BrainId brainId,
        string instructions,
        string prompt,
        string? model,
        string? responseSchemaJson,
        CancellationToken ct)
    {
        var effectivePrompt = string.IsNullOrWhiteSpace(responseSchemaJson)
            ? prompt
            : $"{prompt}\n\nReply with one valid JSON object matching this JSON schema:\n{responseSchemaJson}";
        var testInference = inference ?? services?.GetService<IModelInference>();
        if (testInference is not null && services?.GetService<ModelCatalog>() is null)
        {
            var chosen = string.IsNullOrWhiteSpace(model) ? (ModelId?)null : new ModelId(model);
            var reply = await ModelReply.Answer(
                (req, token) => testInference.Generate(
                    string.IsNullOrWhiteSpace(responseSchemaJson) ? req : req with { Options = (req.Options ?? new InferenceOptions()) with { ResponseSchemaJson = responseSchemaJson } },
                    chosen, token, brainId.Value),
                instructions, effectivePrompt, ct).ConfigureAwait(false);
            return (string.IsNullOrWhiteSpace(responseSchemaJson) ? reply : ModelReply.Object(reply).GetRawText(), model);
        }

        if (services?.GetService<ModelCatalog>() is not null)
        {
            using var lease = await ModelCatalog.ResolveRoleClientAsync(
                services, brainId, ModelRole.Chat, explicitSelection: string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model), ct: ct).ConfigureAwait(false);
            var settings = !string.IsNullOrWhiteSpace(responseSchemaJson) && lease.Descriptor.StructuredOutput == CapabilitySupport.Supported
                ? new InferenceOptions(ResponseSchemaJson: responseSchemaJson) : null;
            var msgs = string.IsNullOrWhiteSpace(instructions)
                ? new List<ChatMessage> { new(ChatRole.User, effectivePrompt) }
                : [new(ChatRole.System, instructions), new(ChatRole.User, effectivePrompt)];
            var response = await lease.Client.GetResponseAsync(msgs, InferenceMapping.CreateOptions(lease.Model, settings, lease.Descriptor), ct).ConfigureAwait(false);
            var answer = (response.Text ?? string.Empty).Trim();
            return (string.IsNullOrWhiteSpace(responseSchemaJson) ? answer : ModelReply.Object(answer).GetRawText(), response.ModelId ?? lease.Model.Model);
        }

        if (context.ClassOf("ai.llm") is not null)
        {
            var llm = brain.Get<ILLM>();
            var selection = string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model);
            if (!string.IsNullOrWhiteSpace(responseSchemaJson))
            {
                var json = await llm.ClassifyJson(prompt, responseSchemaJson, instructions, selection, ct).ConfigureAwait(false);
                return (ModelReply.Object(json).GetRawText(), model);
            }

            return (await llm.Ask(prompt, instructions, selection, ct).ConfigureAwait(false), model);
        }

        throw new NoProviderConfiguredException("No configured AI model provider is available for IAgentAsk.");
    }
}
