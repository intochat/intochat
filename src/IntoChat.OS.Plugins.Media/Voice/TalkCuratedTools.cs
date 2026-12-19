using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Voice;

internal static class TalkCuratedTools
{
    internal static IReadOnlyList<AITool> CreateCuratedVoiceTools(INeuronProxies brain, BrainId brainId)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return
        [
            TalkToolDispatcher.CreateBrainTurnTool(),
            AIFunctionFactory.Create(
                (string query, string? person, int limit, CancellationToken ct) => SearchPersonalMemoryAsync(brain, brainId, query, person, limit, ct),
                name: "personal_memory_search",
                description: "Search the owner's bilingual personal memory (Calendar meetings, Plaud recordings, call transcripts, and chat episodes), returning snippets and MemoryId pointers."),
            AIFunctionFactory.Create(
                (string memoryId, CancellationToken ct) => ReadPersonalMemoryEntryAsync(brain, brainId, memoryId, ct),
                name: "personal_memory_read",
                description: "Read the full authoritative transcript, decisions, and action items of a memory grain from Blob storage by its MemoryId."),
            AIFunctionFactory.Create(
                (string nameOrEmail, CancellationToken ct) => ReadPersonBriefAsync(brain, brainId, nameOrEmail, ct),
                name: "personal_memory_person_brief",
                description: "Fetch a collaborator brief (organization, shared meetings, and open commitments) from RelateDB and personal memory."),
            AIFunctionFactory.Create(
                (string scriptId, string title, string csharpSource, CancellationToken ct) => ProposeBehaviorAsync(brain, brainId, scriptId, title, csharpSource, ct),
                name: "behavior_authoring_propose",
                description: "Compile and propose a sandboxed C# reactive behavior script for owner approval."),
            AIFunctionFactory.Create(
                (string title, string description) => CreateTaskAsync(brain, brainId, title, description),
                name: "tasks_create",
                description: "Create a durable task on the owner's task board."),
        ];
    }

    internal static async Task<(bool Found, string Result)> TryExecuteCuratedToolAsync(
        INeuronProxies brain, BrainId brainId, string toolName, JsonElement? arguments, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);
        if (string.IsNullOrWhiteSpace(toolName) || string.Equals(toolName.Trim(), TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
        {
            return (false, string.Empty);
        }

        var fn = CreateCuratedVoiceTools(brain, brainId)
            .OfType<AIFunction>()
            .FirstOrDefault(f => string.Equals(f.Name, toolName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (fn is null) { return (false, string.Empty); }

        var argDict = new AIFunctionArguments();
        if (arguments is { ValueKind: JsonValueKind.Object } obj)
        {
            foreach (var prop in obj.EnumerateObject()) { argDict[NormalizeCamelArg(prop.Name)] = prop.Value; }
        }

        var result = await fn.InvokeAsync(argDict, ct).ConfigureAwait(false);
        return (true, result?.ToString() ?? string.Empty);
    }

    private static string NormalizeCamelArg(string raw) => raw switch
    {
        "memory_id" => "memoryId",
        "name_or_email" => "nameOrEmail",
        "script_id" => "scriptId",
        "csharp_source" => "csharpSource",
        _ => raw,
    };

    private static async Task<string> ReadPersonalMemoryEntryAsync(INeuronProxies brain, BrainId brainId, string memoryId, CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var entry = await memory.ReadEntry(memoryId, ct).ConfigureAwait(false);
        return entry is null ? $"Memory '{memoryId}' was not found." : JsonSerializer.Serialize(entry, AiModulePascalJsonContext.Default.MemoryEntryRecord);
    }

    private static async Task<string> SearchPersonalMemoryAsync(
        INeuronProxies brain, BrainId brainId, string query, string? person, int limit, CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var hits = await memory.Search(new PersonalMemorySearchRequest(query, Person: person, Limit: limit <= 0 ? 8 : Math.Min(limit, 20)), ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(hits, AiModulePascalJsonContext.Default.PersonalMemoryHitArray);
    }

    private static async Task<string> ReadPersonBriefAsync(INeuronProxies brain, BrainId brainId, string nameOrEmail, CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var brief = await memory.PersonBrief(nameOrEmail, ct).ConfigureAwait(false);
        return brief is null ? "No collaborator brief found." : JsonSerializer.Serialize(brief, AiModulePascalJsonContext.Default.PersonBriefResult);
    }

    private static async Task<string> ProposeBehaviorAsync(
        INeuronProxies brain, BrainId brainId, string scriptId, string title, string csharpSource, CancellationToken ct)
    {
        var authoring = brain.Get<IBehaviorAuthoring>(new NeuronId(brainId, "behavior.authoring", IBehaviorAuthoring.DefaultKey));
        var outcome = await authoring.ProposeScript(new BehaviorScriptProposal(scriptId, title, title, "voice-authored", csharpSource), ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(outcome, AiModulePascalJsonContext.Default.BehaviorProposalOutcome);
    }

    private static async Task<string> CreateTaskAsync(INeuronProxies brain, BrainId brainId, string title, string? description)
    {
        var tasks = brain.Get<ITasks>(ITasks.Key(brainId));
        var created = await tasks.Create(title, description ?? string.Empty).ConfigureAwait(false);
        return JsonSerializer.Serialize(created, AiModulePascalJsonContext.Default.TaskRecord);
    }
}
