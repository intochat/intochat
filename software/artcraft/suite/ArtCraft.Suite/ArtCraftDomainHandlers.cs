namespace ArtCraft.Suite;

internal static class ArtCraftDomainHandlers
{
    public static (string Summary, string? OutputPath, Dictionary<string, string>? Data)? TryApply(
        ArtCraftAppDescriptor descriptor,
        string tool,
        Dictionary<string, string> p,
        ArtCraftStudioStateDocument state)
        => descriptor.Id switch
        {
            "filmcraft" or "videocraft" => ApplyFilmTool(descriptor, tool, p, state),
            "vectorcraft" or "designcraft" => ApplyVectorOrLayoutTool(descriptor, tool, p, state),
            "wordcraft" or "deckcraft" or "pdfcraft" => ApplyDocumentTool(descriptor, tool, p, state),
            "soundcraft" => ApplySoundTool(descriptor, tool, p, state),
            "cadcraft" or "texturecraft" or "materialcraft" or "lightcraft" or "effectcraft" =>
                ApplyCreativeTool(descriptor, tool, p, state),
            _ => null,
        };

    private static (string, string?, Dictionary<string, string>?) ApplyFilmTool(
        ArtCraftAppDescriptor descriptor, string tool, Dictionary<string, string> p, ArtCraftStudioStateDocument state)
    {
        var clip = Read(p, "clip") ?? Read(p, "name") ?? $"Clip {state.Layers.Count + 1}";
        var track = Read(p, "track") ?? "V1";
        state.Layers.Add($"{track} · {clip}");
        state.Metadata["timeline.lastTool"] = tool;
        state.Metadata["timeline.track"] = track;
        return ($"Updated timeline {track} with '{clip}' via {tool}", descriptor.DefaultOutputDocument,
            new() { ["track"] = track, ["clip"] = clip, ["tool"] = tool });
    }

    private static (string, string?, Dictionary<string, string>?) ApplyVectorOrLayoutTool(
        ArtCraftAppDescriptor descriptor, string tool, Dictionary<string, string> p, ArtCraftStudioStateDocument state)
    {
        var item = Read(p, "name") ?? Read(p, "artboard") ?? $"Artboard {state.Layers.Count + 1}";
        state.Layers.Add(item);
        state.Metadata["layout.lastTool"] = tool;
        return ($"Updated {descriptor.Title} item '{item}'", descriptor.DefaultOutputDocument,
            new() { ["item"] = item, ["tool"] = tool });
    }

    private static (string, string?, Dictionary<string, string>?) ApplyDocumentTool(
        ArtCraftAppDescriptor descriptor, string tool, Dictionary<string, string> p, ArtCraftStudioStateDocument state)
    {
        var title = Read(p, "title") ?? Read(p, "slide") ?? Read(p, "section") ?? $"Section {state.Layers.Count + 1}";
        state.Layers.Add(title);
        if (Read(p, "body") is { Length: > 0 } body)
        {
            state.Metadata[$"doc.{title}"] = body;
        }
        state.Metadata["doc.lastTool"] = tool;
        return ($"Updated {descriptor.Title} '{title}'", descriptor.DefaultOutputDocument,
            new() { ["section"] = title, ["tool"] = tool });
    }

    private static (string, string?, Dictionary<string, string>?) ApplySoundTool(
        ArtCraftAppDescriptor descriptor, string tool, Dictionary<string, string> p, ArtCraftStudioStateDocument state)
    {
        var track = Read(p, "track") ?? Read(p, "name") ?? $"Audio {state.Layers.Count + 1}";
        var targetLufs = Read(p, "lufs") ?? "-14.0";
        state.Layers.Add(track);
        state.Metadata["audio.targetLufs"] = targetLufs;
        state.Metadata["audio.lastTool"] = tool;
        return ($"Processed '{track}' at {targetLufs} LUFS via {tool}", descriptor.DefaultOutputDocument,
            new() { ["track"] = track, ["lufs"] = targetLufs });
    }

    private static (string, string?, Dictionary<string, string>?) ApplyCreativeTool(
        ArtCraftAppDescriptor descriptor, string tool, Dictionary<string, string> p, ArtCraftStudioStateDocument state)
    {
        var target = Read(p, "name") ?? Read(p, "node") ?? Read(p, "preset") ?? $"{descriptor.Title} Node {state.Layers.Count + 1}";
        state.Layers.Add(target);
        state.Metadata[$"{descriptor.Id}.lastTool"] = tool;
        return ($"Applied {tool} on '{target}' in {descriptor.Title}", descriptor.DefaultOutputDocument,
            new() { ["target"] = target, ["tool"] = tool });
    }

    private static string? Read(Dictionary<string, string> p, string key)
        => p.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : null;
}
