using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Software.Marketplace.Contracts.Treg;
using IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal sealed record SpecialistDraft(
    string? Title,
    string? Handle,
    string? Instructions,
    string? Description = null,
    string[]? ToolSources = null,
    string? MemoryScope = null,
    Dictionary<string, string>? Settings = null,
    Dictionary<string, string>? Connections = null);

internal sealed record SpecialistAuthoringResult(
    bool Succeeded,
    string? AppId = null,
    string? Handle = null,
    string? Title = null,
    SoftwareScreenSpec? Manifest = null,
    string? Error = null)
{
    public static SpecialistAuthoringResult Fail(string error) => new(false, Error: error);
}

internal static class SpecialistAuthoring
{
    public static SpecialistAuthoringResult PrepareCreate(SpecialistDraft draft, string? brainId = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!AgentAppPolicy.TryNormalizeHandle(draft.Handle, out var handle, out var handleErr)) { return SpecialistAuthoringResult.Fail(handleErr ?? "Invalid specialist handle."); }
        if (string.IsNullOrWhiteSpace(draft.Instructions)) { return SpecialistAuthoringResult.Fail("Specialist instructions are required."); }
        if (!TryParseMemoryScope(draft.MemoryScope, out var scope, out var scopeErr)) { return SpecialistAuthoringResult.Fail(scopeErr!); }
        var appId = handle[1..];
        var title = string.IsNullOrWhiteSpace(draft.Title) ? HumanizeSlug(appId) : draft.Title.Trim();
        var desc = string.IsNullOrWhiteSpace(draft.Description) ? $"Custom specialist {handle}" : draft.Description.Trim();
        try
        {
            var tools = (draft.ToolSources ?? []).Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()).Distinct(StringComparer.Ordinal).ToArray();
            var manifest = SoftwareScreenSpec.ForSpecialist(title, desc, new AppAgent(draft.Instructions.Trim(), null, handle, tools.Length > 0 ? tools : null, scope));
            _ = AgentAppPolicy.Definition(manifest, draft.Connections, appId, brainId);
            return new(true, appId, handle, manifest.Title, manifest);
        }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return SpecialistAuthoringResult.Fail(ex.Message); }
    }

    public static SpecialistAuthoringResult PrepareSkillImport(
        string? fileName, string? markdown, string? handleOverride = null, string[]? toolSourcesOverride = null,
        string? memoryScopeOverride = null, bool includeTregSlot = false, string? brainId = null)
    {
        if (string.IsNullOrWhiteSpace(markdown)) { return SpecialistAuthoringResult.Fail("SKILL.md content is required."); }
        MemoryScope? parsedScope = null;
        if (!string.IsNullOrWhiteSpace(memoryScopeOverride))
        {
            if (!TryParseMemoryScope(memoryScopeOverride, out var scope, out var scopeErr)) { return SpecialistAuthoringResult.Fail(scopeErr!); }
            parsedScope = scope;
        }
        try
        {
            var file = new SkillFile(string.IsNullOrWhiteSpace(fileName) ? "SKILL.md" : fileName.Trim(), markdown);
            var manifest = SkillImport.ToApp(file, handle: handleOverride, toolSources: toolSourcesOverride, memoryScope: parsedScope, includeTregSlot: includeTregSlot);
            var appId = !string.IsNullOrWhiteSpace(manifest.Agent?.Handle) ? manifest.Agent.Handle[1..] : SkillImport.AppIdOf(file);
            var resolvedHandle = !string.IsNullOrWhiteSpace(manifest.Agent?.Handle) ? manifest.Agent.Handle : AgentAppPolicy.NormalizeHandle(appId);
            var finalManifest = string.Equals(manifest.Agent?.Handle, resolvedHandle, StringComparison.Ordinal)
                ? manifest : (manifest with { Agent = manifest.Agent! with { Handle = resolvedHandle } }).Validated();
            _ = AgentAppPolicy.Definition(finalManifest, null, appId, brainId);
            return new(true, appId, resolvedHandle, finalManifest.Title, finalManifest);
        }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return SpecialistAuthoringResult.Fail(ex.Message); }
    }

    public static bool TryParseMemoryScope(string? raw, out MemoryScope scope, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) { scope = MemoryScope.None; return true; }
        switch (raw.Trim().ToLowerInvariant())
        {
            case "none": scope = MemoryScope.None; return true;
            case "isolated":
            case "isolatedbotscope":
            case "isolated-bot-scope":
            case "isolated_bot_scope": scope = MemoryScope.IsolatedBotScope; return true;
            default: scope = MemoryScope.None; error = $"Unknown memory scope '{raw.Trim()}'. Choose 'none' or 'isolated'."; return false;
        }
    }

    private static string HumanizeSlug(string slug)
    {
        var parts = slug.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "Specialist" : string.Join(' ', parts.Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
    }
}
