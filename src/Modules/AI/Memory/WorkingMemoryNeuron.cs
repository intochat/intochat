using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.UI;
using static IntoChat.OS.Modules.AI.Memory.WorkingMemoryHelpers;

namespace IntoChat.OS.Modules.AI.Memory;

[GenerateSerializer, Alias("ai.working-memory.state")]
[ExportableState]
internal sealed record WorkingMemoryState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public WorkingMemorySlice[] Slices { get; init; } = [];
    [Id(2)] public WorkingMemoryScratchpad LiveScratchpad { get; init; } = new();
    [Id(3)] public WorkingMemoryScratchpad? FrozenScratchpad { get; init; }
    [Id(4)] public string? FrozenSessionId { get; init; }
    [Id(5)] public ContextBrief[] Briefs { get; init; } = [];
}

[Neuron(IWorkingMemory.NeuronType, State = "working-memory")]
internal sealed class WorkingMemoryNeuron(ISecretRedactor? redactor = null)
    : Neuron<WorkingMemoryState>, IWorkingMemory
{
    internal const int MaxSoulCharacters = 3_000;
    internal const int MaxUserCharacters = 2_000;
    internal const int MaxProjectCharacters = 2_000;
    internal const int MaxBriefCharacters = 16_000;
    internal const int MaxBriefCount = 128;

    public Task<WorkingMemorySnapshot> Read() => Task.FromResult(new WorkingMemorySnapshot
    {
        Revision = State.Revision,
        Slices = [.. State.Slices],
        LiveScratchpad = State.LiveScratchpad,
        FrozenScratchpad = State.FrozenScratchpad,
        FrozenSessionId = State.FrozenSessionId,
        Briefs = [.. State.Briefs.Select(ToSummary)],
    });

    public Task<WorkingMemoryStartupPack> ReadStartupPack() => Task.FromResult(BuildStartupPack(State));

    public async Task<WorkingMemoryStartupPack> FreezeSession(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var normalized = sessionId.Trim();
        if (string.Equals(State.FrozenSessionId, normalized, StringComparison.Ordinal) && State.FrozenScratchpad is not null)
        {
            return BuildStartupPack(State);
        }

        var next = State with { Revision = State.Revision + 1, FrozenScratchpad = State.LiveScratchpad, FrozenSessionId = normalized };
        await PersistAsync(next).ConfigureAwait(true);
        return BuildStartupPack(next);
    }

    public async Task<WorkingMemoryScratchpad> UpsertScratchpad(WorkingMemorySection section, string entry, string? replaceMatching = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entry);
        await Check("UpsertScratchpad", NoRawSecretRule(entry));
        var clean = CollapseSingleLine(await MaskAsync(entry).ConfigureAwait(true));
        var updated = UpsertItems(ItemsOf(State.LiveScratchpad, section), clean, replaceMatching);
        var candidate = Consolidate(WithSection(State.LiveScratchpad, section, updated));
        await Check("UpsertScratchpad", ScratchpadCapRule(candidate));
        await PersistAsync(State with { Revision = State.Revision + 1, LiveScratchpad = candidate }).ConfigureAwait(true);
        return candidate;
    }

    public async Task<WorkingMemoryScratchpad> RemoveScratchpad(WorkingMemorySection section, string match)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(match);
        var needle = match.Trim();
        var current = ItemsOf(State.LiveScratchpad, section);
        var filtered = current.Where(item => !item.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (filtered.Length == current.Length) { return State.LiveScratchpad; }

        var candidate = WithSection(State.LiveScratchpad, section, filtered);
        await PersistAsync(State with { Revision = State.Revision + 1, LiveScratchpad = candidate }).ConfigureAwait(true);
        return candidate;
    }

    public async Task<WorkingMemoryScratchpad> SetScratchpad(WorkingMemoryScratchpad scratchpad)
    {
        ArgumentNullException.ThrowIfNull(scratchpad);
        var rawCombined = string.Join('\n', scratchpad.ActiveThreads.Concat(scratchpad.EnvironmentNotes).Concat(scratchpad.PendingDecisions));
        await Check("SetScratchpad", NoRawSecretRule(rawCombined));
        var masked = new WorkingMemoryScratchpad(
            await MaskLinesAsync(scratchpad.ActiveThreads).ConfigureAwait(true),
            await MaskLinesAsync(scratchpad.EnvironmentNotes).ConfigureAwait(true),
            await MaskLinesAsync(scratchpad.PendingDecisions).ConfigureAwait(true));
        var consolidated = Consolidate(masked);
        await Check("SetScratchpad", ScratchpadCapRule(consolidated));
        await PersistAsync(State with { Revision = State.Revision + 1, LiveScratchpad = consolidated }).ConfigureAwait(true);
        return consolidated;
    }

    public async Task<WorkingMemorySlice> SetSlice(WorkingMemorySliceKind kind, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        await Check("SetSlice", NoRawSecretRule(content));
        var masked = (await MaskAsync(content).ConfigureAwait(true)).Trim();
        var cap = MaxSliceChars(kind);
        await Check("SetSlice", IntoChat.OS.UI.Decision.Rule("slice_cap_exceeded", (Text: masked, Cap: cap),
            static s => s.Text.Length > s.Cap, $"Slice '{kind}' is {masked.Length} characters; cap is {cap} characters."));

        var slice = new WorkingMemorySlice(kind, masked, Context.Time.GetUtcNow());
        var slices = State.Slices.Where(existing => existing.Kind != kind).Append(slice).OrderBy(s => s.Kind).ToArray();
        await PersistAsync(State with { Revision = State.Revision + 1, Slices = slices }).ConfigureAwait(true);
        return slice;
    }

    public Task<WorkingMemorySlice?> GetSlice(WorkingMemorySliceKind kind)
        => Task.FromResult(State.Slices.FirstOrDefault(s => s.Kind == kind));

    public async Task<ContextBriefSummary> PutBrief(string key, string title, string category, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        await Check("PutBrief", NoRawSecretRule(content));

        var normalizedKey = key.Trim();
        var normalizedCategory = string.IsNullOrWhiteSpace(category) ? "project" : category.Trim().ToLowerInvariant();
        var maskedContent = (await MaskAsync(content).ConfigureAwait(true)).Trim();
        await Check("PutBrief",
            IntoChat.OS.UI.Decision.Rule("brief_key_too_long", normalizedKey, static k => k.Length > 120, "Context brief key must be at most 120 characters."),
            IntoChat.OS.UI.Decision.Rule("brief_cap_exceeded", maskedContent, static c => c.Length > MaxBriefCharacters, $"Context brief '{normalizedKey}' is {maskedContent.Length} characters; cap is {MaxBriefCharacters}."));

        var brief = new ContextBrief(normalizedKey, title.Trim(), normalizedCategory, maskedContent, Context.Time.GetUtcNow());
        var updated = State.Briefs.Where(e => !string.Equals(e.Key, normalizedKey, StringComparison.OrdinalIgnoreCase)).Append(brief).TakeLast(MaxBriefCount).ToArray();
        await PersistAsync(State with { Revision = State.Revision + 1, Briefs = updated }).ConfigureAwait(true);
        return ToSummary(brief);
    }

    public async Task<bool> RemoveBrief(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) { return false; }
        var trimmed = key.Trim();
        var filtered = State.Briefs.Where(existing => !string.Equals(existing.Key, trimmed, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (filtered.Length == State.Briefs.Length) { return false; }
        await PersistAsync(State with { Revision = State.Revision + 1, Briefs = filtered }).ConfigureAwait(true);
        return true;
    }

    public Task<ContextBrief?> GetBrief(string key)
        => string.IsNullOrWhiteSpace(key)
            ? Task.FromResult<ContextBrief?>(null)
            : Task.FromResult(State.Briefs.FirstOrDefault(b => string.Equals(b.Key, key.Trim(), StringComparison.OrdinalIgnoreCase)));

    public Task<ContextBriefSummary[]> ListBriefs(string? category = null)
    {
        var query = string.IsNullOrWhiteSpace(category)
            ? State.Briefs
            : State.Briefs.Where(b => string.Equals(b.Category, category.Trim(), StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(query.OrderBy(b => b.Key, StringComparer.OrdinalIgnoreCase).Select(ToSummary).ToArray());
    }

    private Task PersistAsync(WorkingMemoryState next)
        => Save(next, new WorkingMemoryChanged(Id.FullKey(), next.Revision, next.LiveScratchpad.CharacterCount, next.Briefs.Length));

    private async Task<string> MaskAsync(string text)
        => redactor is null ? text : (await redactor.Redact(text, CancellationToken.None).ConfigureAwait(true)) ?? text;

    private async Task<string[]> MaskLinesAsync(string[]? lines)
    {
        if (lines is null || lines.Length == 0) { return []; }
        var result = new List<string>(lines.Length);
        foreach (var line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line)) { result.Add(CollapseSingleLine(await MaskAsync(line).ConfigureAwait(true))); }
        }
        return [.. result];
    }
}
