using System;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("remove-background" or "smart-remove-background"))
    {
        continue;
    }

    var text = routed.Text?.Trim() ?? string.Empty;
    var path = ExtractImagePath(text);
    if (string.IsNullOrWhiteSpace(path))
    {
        await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
            "remove-background",
            "Specify or attach an image path (for example `/work/portrait.png`) to remove its background.",
            ct: ct);
        continue;
    }

    var normalized = path.Replace('\\', '/');
    if (!normalized.StartsWith('/') && !normalized.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !(normalized.Length >= 2 && normalized[1] == ':'))
    {
        normalized = "/" + normalized;
    }

    var dot = normalized.LastIndexOf('.');
    var slash = normalized.LastIndexOf('/');
    var outputPath = (dot > slash ? normalized[..dot] : normalized) + ".nobg.png";

    var perception = await Brain.Get<IEntityPerception>().InspectImageAsync(normalized, ct);
    var gate = Brain.Get<IDecisionGate>();
    var gateResult = await gate.EvaluateAsync(
        new DecisionStimulus(
            Domain: "photocraft.remove-bg.strategy",
            ContextText: normalized,
            CandidateActions: ["fast-white-mask", "chroma-key-fast", "neural-matting"],
            FeatureVector: perception.Vector,
            VectorRepresentation: perception.Representation),
        ct);

    var strategy = !gateResult.Abstained && !string.IsNullOrWhiteSpace(gateResult.ChosenAction)
        ? gateResult.ChosenAction!
        : (perception.FastBackdropCandidate ? "fast-white-mask" : "neural-matting");

    if (gateResult.Abstained)
    {
        await gate.RecordOutcomeAsync(
            new DecisionOutcome(
                Domain: "photocraft.remove-bg.strategy",
                ContextText: normalized,
                Action: strategy,
                OutcomeScore: 1.0,
                FeatureVector: perception.Vector,
                VectorRepresentation: perception.Representation),
            ct);
    }

    var paramsJson = strategy switch
    {
        "fast-white-mask" => "{\"strategy\":\"fast-white-mask\",\"featherPx\":1,\"threshold\":242,\"output\":\"layer-mask\"}",
        "chroma-key-fast" => "{\"strategy\":\"chroma-key-fast\",\"featherPx\":1,\"tolerance\":36,\"output\":\"layer-mask\"}",
        _ => "{\"strategy\":\"neural-matting\",\"featherPx\":2,\"output\":\"layer-mask\"}",
    };

    var result = await Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey).EditDocument(
        app: "photocraft",
        documentPath: normalized,
        commandId: "layer.removeBackground",
        paramsJson: paramsJson,
        outputPath: outputPath,
        ct: ct);

    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
        "remove-background",
        $"Background removed via PhotoCraft (`{result.CommandId}`, strategy `{strategy}`, perception {perception.ElapsedMs:F2}ms): `{result.InputDocument}` -> `{result.OutputDocument}`",
        ct: ct);
}

static string? ExtractImagePath(string text)
{
    if (string.IsNullOrWhiteSpace(text))
    {
        return null;
    }

    var quoted = Regex.Match(text, "[\"`']([^\"`']+\\.(?:png|jpe?g|webp|bmp|gif|tiff?))[\"`']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    if (quoted.Success)
    {
        return quoted.Groups[1].Value.Trim();
    }

    var dataUri = Regex.Match(text, @"(data:image/[a-zA-Z0-9.+-]+;base64,[A-Za-z0-9+/=]+)", RegexOptions.CultureInvariant);
    if (dataUri.Success)
    {
        return dataUri.Groups[1].Value.Trim();
    }

    var pathMatch = Regex.Match(text, @"((?:[A-Za-z]:[/\\]|/)?[^\s""'`<>|]+?\.(?:png|jpe?g|webp|bmp|gif|tiff?))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    return pathMatch.Success ? pathMatch.Groups[1].Value.Trim('"', '\'', '`', ',', ';', '.', ')', ']') : null;
}
