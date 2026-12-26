using IntoChat.Software.Marketplace.Contracts.Treg;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Globalization;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal static class SkillImport
{
    private const int MaxDerivedDescriptionLength = 240;
    public const int MaxSkillContentLength = 128 * 1024;

    public static SoftwareScreenSpec ToApp(
        SkillFile file, ModelSelection? model = null, string? handle = null,
        string[]? toolSources = null, MemoryScope? memoryScope = null, bool includeTregSlot = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        if ((file.Content?.Length ?? 0) > MaxSkillContentLength)
        { throw new InvalidDataException($"Skill file exceeds the {MaxSkillContentLength:N0}-character limit."); }
        var parsed = Parse(file);
        if (string.IsNullOrWhiteSpace(parsed.Instructions)) { throw new InvalidDataException("Skill file must contain non-empty Markdown instructions."); }
        var title = ResolveTitle(parsed, file.Name);
        if (string.IsNullOrWhiteSpace(title)) { throw new InvalidDataException("Skill file must declare a title, name, or top-level heading."); }
        var resolvedHandle = !string.IsNullOrWhiteSpace(handle) ? handle : !string.IsNullOrWhiteSpace(parsed.Handle) ? parsed.Handle : null;
        var manifest = new SoftwareScreenSpec(title, ResolveDescription(parsed, title), [], [],
            includeTregSlot ? [TregPreset.Slot(required: true)] : [], Icon: parsed.Icon, Category: parsed.Category ?? "Skills", Launch: parsed.Launch,
            Agent: new AppAgent(parsed.Instructions, model, string.IsNullOrWhiteSpace(resolvedHandle) ? null : resolvedHandle,
                toolSources is { Length: > 0 } ? toolSources : null, memoryScope ?? parsed.MemoryScope));
        return manifest.Validated();
    }

    public static string AppIdOf(SkillFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var parsed = Parse(file);
        var slug = ToSlug(!string.IsNullOrWhiteSpace(parsed.Name) ? parsed.Name : StripSkillSuffix(file.Name));
        return slug.Length == 0 ? throw new InvalidDataException($"Skill file '{file.Name}' cannot produce a valid app id slug.") : slug;
    }

    private sealed record ParsedSkill(
        string? Name, string? Title, string? Description, string? Icon, string? Category, AppLaunch Launch,
        string? Handle, MemoryScope MemoryScope, string? FirstHeading, string? FirstParagraph, string Instructions);

    private static ParsedSkill Parse(SkillFile file)
    {
        var raw = file.Content ?? string.Empty;
        if (raw.Length > 0 && raw[0] == '\uFEFF') { raw = raw[1..]; }
        var normalized = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var fm = YamlFrontmatterParser.ParseFrontmatter(normalized, out var body);
        var instructions = body.Trim();
        var (firstHeading, firstParagraph) = InspectBody(instructions);
        fm.TryGetValue("name", out var name);
        fm.TryGetValue("title", out var title);
        fm.TryGetValue("description", out var description);
        fm.TryGetValue("icon", out var icon);
        fm.TryGetValue("category", out var category);
        fm.TryGetValue("handle", out var handle);
        var memoryScope = TryGetScope(fm);
        var launch = fm.TryGetValue("launch", out var lv) && string.Equals(lv, "maximized", StringComparison.OrdinalIgnoreCase)
            ? AppLaunch.Maximized : AppLaunch.Windowed;
        return new(name, title, description, icon, category, launch, handle, memoryScope, firstHeading, firstParagraph, instructions);
    }

    private static MemoryScope TryGetScope(Dictionary<string, string> fm)
    {
        if (!fm.TryGetValue("memory_scope", out var v) && !fm.TryGetValue("memoryscope", out v)) { return MemoryScope.None; }
        return v.Trim().ToLowerInvariant() switch
        {
            "none" => MemoryScope.None,
            "isolated" or "isolatedbotscope" or "isolated-bot-scope" or "isolated_bot_scope" => MemoryScope.IsolatedBotScope,
            _ => throw new InvalidDataException($"Unknown memory_scope '{v}'. Expected 'none' or 'isolated'."),
        };
    }

    private static (string? FirstHeading, string? FirstParagraph) InspectBody(string instructions)
    {
        string? firstHeading = null, firstParagraph = null;
        var inCodeFence = false;
        foreach (var rawLine in instructions.Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal)) { inCodeFence = !inCodeFence; continue; }
            if (inCodeFence || trimmed.Length == 0) { continue; }
            if (trimmed[0] == '#')
            {
                var h = trimmed.TrimStart('#').Trim();
                if (firstHeading is null && trimmed.StartsWith("# ", StringComparison.Ordinal) && h.Length > 0) { firstHeading = h; }
                continue;
            }
            if (firstParagraph is null && trimmed[0] is not ('-' or '*' or '|' or '>'))
            {
                firstParagraph = trimmed.Length <= MaxDerivedDescriptionLength ? trimmed : trimmed[..(MaxDerivedDescriptionLength - 3)].TrimEnd() + "...";
            }
        }
        return (firstHeading, firstParagraph);
    }

    private static string ResolveTitle(ParsedSkill p, string fallbackFile)
    {
        if (!string.IsNullOrWhiteSpace(p.Title)) { return p.Title.Trim(); }
        if (!string.IsNullOrWhiteSpace(p.FirstHeading)) { return p.FirstHeading.Trim(); }
        return HumanizeIdentifier(!string.IsNullOrWhiteSpace(p.Name) ? p.Name : StripSkillSuffix(fallbackFile));
    }

    private static string ResolveDescription(ParsedSkill p, string fallbackTitle)
        => !string.IsNullOrWhiteSpace(p.Description) ? p.Description.Trim()
           : !string.IsNullOrWhiteSpace(p.FirstParagraph) ? p.FirstParagraph.Trim() : fallbackTitle;

    private static string StripSkillSuffix(string rawName)
    {
        var value = (rawName ?? string.Empty).Trim().Replace('\\', '/');
        if (value.EndsWith("/SKILL.md", StringComparison.OrdinalIgnoreCase)) { value = value[..^"/SKILL.md".Length]; }
        else if (value.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)) { return string.Empty; }
        else if (value.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) { value = value[..^".md".Length]; }
        var lastSlash = value.LastIndexOf('/');
        return lastSlash >= 0 ? value[(lastSlash + 1)..] : value;
    }

    private static string HumanizeIdentifier(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return string.Empty; }
        var words = raw.Split(['-', '_', '/', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sb = new StringBuilder();
        foreach (var word in words)
        {
            if (sb.Length > 0) { sb.Append(' '); }
            if (word.Length == 1) { sb.Append(char.ToUpper(word[0], CultureInfo.InvariantCulture)); }
            else if (word.All(char.IsUpper)) { sb.Append(word); }
            else { sb.Append(char.ToUpper(word[0], CultureInfo.InvariantCulture)).Append(word[1..]); }
        }
        return sb.ToString();
    }

    private static string ToSlug(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return string.Empty; }
        var sb = new StringBuilder(raw.Length);
        var prevDash = true;
        foreach (var ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); prevDash = false; }
            else if (!prevDash) { sb.Append('-'); prevDash = true; }
        }
        while (sb.Length > 0 && sb[^1] == '-') { sb.Length--; }
        return sb.ToString();
    }
}