using System.Text.Json.Serialization;
using DigitalBrain.Components;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.Apps;

public sealed record AppManifest(
    string Title,
    string Description,
    AppOperation[] Operations,
    AppSetting[] Settings,
    AppSlot[] Slots,
    string? Icon = null,
    AppToolbarEntry[]? Toolbar = null,
    AppRequirements? Requires = null,
    bool Headless = false,
    double? SideWidth = null,
    int? Dock = null,
    bool Studio = false,
    string? Category = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    AppLaunch Launch = AppLaunch.Windowed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    AppAgent? Agent = null)
{
    public static AppManifest From(ComponentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var rawId = manifest.Id.Value ?? string.Empty;
        var fallbackTitle = rawId.StartsWith("app.", StringComparison.Ordinal) ? rawId["app.".Length..] : rawId;
        var title = !string.IsNullOrWhiteSpace(manifest.Face?.Title) ? manifest.Face!.Title : fallbackTitle;
        var operations = manifest.Operations.Select(static op => new AppOperation(op.Name, op.Description)).ToArray();
        return new AppManifest(
            title,
            manifest.Face?.Description ?? string.Empty,
            operations,
            [],
            [],
            Icon: manifest.Face?.Icon,
            Dock: manifest.Face?.Dock,
            Category: manifest.Face?.Category,
            Launch: manifest.Face?.Maximized == true ? AppLaunch.Maximized : AppLaunch.Windowed);
    }

    public static AppManifest ForSpecialist(
        string title,
        string? description,
        AppAgent agent,
        AppSlot[]? slots = null,
        string category = "Specialists")
    {
        ArgumentNullException.ThrowIfNull(agent);
        return new AppManifest(title, description ?? string.Empty, [], [], slots ?? [], Category: category, Agent: agent).Validated();
    }

    public AppManifest Validated()
    {
        var title = Title ?? string.Empty;
        var description = Description ?? string.Empty;
        var operations = Operations ?? [];
        var settings = Settings ?? [];
        var slots = Slots ?? [];
        ValidateDeclarations(operations, settings, Toolbar);
        var (requiredCapabilities, requiredConnectors) = CollectSlotRequirements(slots);
        var mergedRequires = MergeSlotRequirements(Requires, requiredCapabilities, requiredConnectors)?.Validated();
        var agent = ValidateAgent(Agent, operations);
        return ReferenceEquals(title, Title) && ReferenceEquals(description, Description)
            && ReferenceEquals(operations, Operations) && ReferenceEquals(settings, Settings)
            && ReferenceEquals(slots, Slots) && ReferenceEquals(mergedRequires, Requires) && ReferenceEquals(agent, Agent)
            ? this
            : this with
            {
                Title = title,
                Description = description,
                Operations = operations,
                Settings = settings,
                Slots = slots,
                Requires = mergedRequires,
                Agent = agent,
            };
    }

    private static void ValidateDeclarations(AppOperation[] operations, AppSetting[] settings, AppToolbarEntry[]? toolbar)
    {
        if (operations.Any(static o => o is null || string.IsNullOrWhiteSpace(o.Name)))
        { throw new InvalidDataException("Every declared operation must have a name."); }
        if (settings.Any(static s => s is null || string.IsNullOrWhiteSpace(s.Name)))
        { throw new InvalidDataException("Every declared setting must have a name."); }
        foreach (var entry in toolbar ?? [])
        {
            if (entry is null) { throw new InvalidDataException("Toolbar entries cannot be null."); }
            if (!operations.Any(op => op.Name == entry.Operation))
            {
                throw new InvalidDataException($"Toolbar entry '{entry.Operation}' is not an operation of this app. It offers: "
                    + string.Join(", ", operations.Select(op => op.Name)) + ".");
            }
            if (entry.Kind is not (AppToolbarKinds.Button or AppToolbarKinds.Toggle or AppToolbarKinds.Slider or AppToolbarKinds.Text))
            { throw new InvalidDataException($"Toolbar entry '{entry.Operation}' has kind '{entry.Kind}'; a kind is button, toggle, slider or text."); }
            if (entry.Kind == AppToolbarKinds.Slider && !(entry.Min < entry.Max))
            { throw new InvalidDataException($"Toolbar slider '{entry.Operation}' needs min below max."); }
        }
    }

    private static (List<string>? Capabilities, List<string>? Connectors) CollectSlotRequirements(AppSlot[] slots)
    {
        var slotNames = new HashSet<string>(StringComparer.Ordinal);
        List<string>? capabilities = null;
        List<string>? connectors = null;
        foreach (var slot in slots)
        {
            if (slot is null || string.IsNullOrWhiteSpace(slot.Name)) { throw new InvalidDataException("Every declared slot must have a name."); }
            if (!slotNames.Add(slot.Name)) { throw new InvalidDataException($"Duplicate slot '{slot.Name}'."); }
            AddSlotRequirement(slot, ref capabilities, ref connectors);
        }
        return (capabilities, connectors);
    }

    private static void AddSlotRequirement(AppSlot slot, ref List<string>? capabilities, ref List<string>? connectors)
    {
        var connector = slot.Connector ?? string.Empty;
        if (slot.Capability is { } capability)
        {
            if (connector.Length > 0)
            { throw new InvalidDataException($"Slot '{slot.Name}' binds both capability '{capability}' and module '{connector}'; bind one."); }
            if (slot.Required) { capabilities ??= []; if (!capabilities.Contains(capability, StringComparer.Ordinal)) { capabilities.Add(capability); } }
            return;
        }
        if (connector.Length == 0) { throw new InvalidDataException($"Slot '{slot.Name}' binds nothing; give it a capability such as storage@1."); }
        if (slot.Required) { connectors ??= []; if (!connectors.Contains(connector, StringComparer.Ordinal)) { connectors.Add(connector); } }
    }

    private static AppRequirements? MergeSlotRequirements(
        AppRequirements? existing, List<string>? requiredCapabilities, List<string>? requiredConnectors)
    {
        var missingCapabilities = requiredCapabilities is { Count: > 0 }
            ? requiredCapabilities.Where(c => !(existing?.Capabilities ?? []).Contains(c, StringComparer.Ordinal)).ToArray()
            : [];
        var missingConnectors = requiredConnectors is { Count: > 0 }
            ? requiredConnectors.Where(c => !(existing?.Connectors ?? []).Contains(c, StringComparer.Ordinal)).ToArray()
            : [];
        if (missingCapabilities.Length == 0 && missingConnectors.Length == 0) { return existing; }
        var mergedCapabilities = missingCapabilities.Length > 0 ? [.. existing?.Capabilities ?? [], .. missingCapabilities] : existing?.Capabilities;
        var mergedConnectors = missingConnectors.Length > 0 ? [.. existing?.Connectors ?? [], .. missingConnectors] : existing?.Connectors;
        return existing is null
            ? new AppRequirements(Connectors: mergedConnectors, Capabilities: mergedCapabilities)
            : existing with { Connectors = mergedConnectors, Capabilities = mergedCapabilities };
    }

    private static AppAgent? ValidateAgent(AppAgent? agent, AppOperation[] operations)
    {
        if (agent is null) { return null; }
        if (string.IsNullOrWhiteSpace(agent.Instructions)) { throw new InvalidDataException("An agent app requires non-empty instructions."); }
        if (operations.Length > 0) { throw new InvalidDataException("Agent apps cannot declare operations in this version."); }
        if (!Enum.IsDefined(agent.MemoryScope)) { throw new InvalidDataException($"Agent memory scope '{agent.MemoryScope}' is not supported."); }
        var normalizedHandle = agent.Handle is not null ? AppAgentHandle.Normalize(agent.Handle) : null;
        var validatedToolSources = ValidateToolSources(agent.ToolSources);
        return string.Equals(normalizedHandle, agent.Handle, StringComparison.Ordinal) && ReferenceEquals(validatedToolSources, agent.ToolSources)
            ? agent
            : agent with { Handle = normalizedHandle, ToolSources = validatedToolSources };
    }

    private static string[]? ValidateToolSources(string[]? rawSources)
    {
        if (rawSources is null) { return null; }
        if (rawSources.Length > 64) { throw new InvalidDataException("Agent tool sources cannot exceed 64 entries."); }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clean = new string[rawSources.Length];
        for (var i = 0; i < rawSources.Length; i++)
        {
            var (trimmed, _) = AppAgentToolSourcePolicy.ValidateKeyFormat(rawSources[i]);
            if (!seen.Add(trimmed)) { throw new InvalidDataException($"Agent tool source '{trimmed}' is listed more than once."); }
            clean[i] = trimmed;
        }
        return clean;
    }
}
