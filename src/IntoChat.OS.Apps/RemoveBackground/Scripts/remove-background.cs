using System;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;

// @remove-background: Marketplace skill powered by PhotoCraft MCP (IArtCraftStudio) over the Brain workspace mount.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not "remove-background")
    {
        continue;
    }

    var text = routed.Text?.Trim() ?? string.Empty;
    var imagePath = await Brain.Get<ILLM>().Ask(
        $"Extract only the image file path (e.g. /work/portrait.png) from this request, or reply NONE if no image is named: {text}",
        "Return only the file path or NONE.",
        cancellationToken: ct);

    var path = imagePath?.Trim().Trim('"', '\'', '`');
    if (string.IsNullOrWhiteSpace(path) || string.Equals(path, "NONE", StringComparison.OrdinalIgnoreCase))
    {
        await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
            "remove-background",
            "Specify or attach an image path (for example `/work/portrait.png`) to remove its background.",
            ct: ct);
        continue;
    }

    var normalized = path.Replace('\\', '/');
    if (!normalized.StartsWith('/')) { normalized = "/" + normalized; }
    var dot = normalized.LastIndexOf('.');
    var slash = normalized.LastIndexOf('/');
    var outputPath = (dot > slash ? normalized[..dot] : normalized) + ".nobg.png";

    var result = await Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey).EditDocument(
        app: "photocraft",
        documentPath: normalized,
        commandId: "layer.removeBackground",
        paramsJson: "{\"featherPx\":1,\"output\":\"layer-mask\"}",
        outputPath: outputPath,
        ct: ct);

    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
        "remove-background",
        $"Background removed via PhotoCraft (`{result.CommandId}`): `{result.InputDocument}` -> `{result.OutputDocument}`",
        ct: ct);
}
