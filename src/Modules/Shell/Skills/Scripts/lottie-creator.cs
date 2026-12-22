using System.Text.Json;
using IntoChat.OS.Graph;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Orchestration;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;

HashSet<string> seenEntries = new(StringComparer.Ordinal);

static (string Archetype, int Width, int Height) ResolveArchetype(string brief)
{
    var lower = brief.ToLowerInvariant();
    if (lower.Contains("logo-sting") || lower.Contains("logo sting") || lower.Contains("sting") || lower.Contains("intro logo"))
    {
        return ("logo-sting", 1080, 1080);
    }

    if (lower.Contains("mascot") || lower.Contains("character"))
    {
        return ("mascot", 700, 700);
    }

    if (lower.Contains("illustration") || lower.Contains("scene") || lower.Contains("hero"))
    {
        return ("illustration", 800, 600);
    }

    if (lower.Contains("micro-interaction") || lower.Contains("micro interaction") || lower.Contains("toggle") || lower.Contains("button"))
    {
        return ("micro-interaction", 128, 128);
    }

    if (lower.Contains("loader") || lower.Contains("spinner") || lower.Contains("loading"))
    {
        return ("loader", 128, 128);
    }

    return ("icon", 64, 64);
}

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("intochat/lottie-creator" or "into-chat/lottie-creator" or "lottie-creator"))
    {
        continue;
    }

    if (!string.IsNullOrWhiteSpace(routed.EntryId.Value) && !seenEntries.Add($"{routed.Id.Value}:{routed.EntryId.Value}"))
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text)
        ? "Create a clean 60fps icon Lottie animation."
        : routed.Text.Trim();

    var (archetype, width, height) = ResolveArchetype(brief);
    var runId = OrchestrationId.From("intochat/lottie-creator", $"{archetype}:{routed.EntryId.Value}");
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start("intochat/lottie-creator", $"{archetype}:{routed.EntryId.Value}", $"Lottie Creator ({archetype})", routed.Id.Value, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Lottie Creator ({archetype})", TotalSteps: 4)], ct: ct);

    var plan = await Brain.Get<ILLM>().Ask(
        $"Design a {width}x{height} @ 60fps {archetype} .lottie animation plan for EffectCraft (comp.new + batch commands + file.exportLottie) for: {brief}",
        "You are @lottie-creator. Produce a concise layer breakdown, palette, and 60fps EffectCraft batch animation spec.",
        cancellationToken: ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 1), ct);

    var studio = Brain.Get<IArtCraftStudio>();
    await studio.Open("effectcraft", ct);

    var openArgs = JsonSerializer.Serialize(
        new { project = $"{archetype}-lottie", createIfMissing = true },
        JsonSerializerOptions.Web);
    var openResult = await studio.RunTool("effectcraft", "open_project", openArgs, ct);

    var newCompArgs = JsonSerializer.Serialize(
        new
        {
            command = "comp.new",
            args = new { name = $"{archetype}-lottie", width, height, fps = 60, duration = 2.0 },
        },
        JsonSerializerOptions.Web);
    var compResult = await studio.RunTool("effectcraft", "command_run", newCompArgs, ct);

    var sceneCommands = new object[]
    {
        new { command = "layer.addShape", args = new { name = $"{archetype}-glow-ring", kind = "ellipse", cx = width / 2, cy = height / 2, rx = Math.Max(8, width / 3), ry = Math.Max(8, height / 3), stroke = "#6EE7B7", strokeWidth = Math.Max(2, width / 24) } },
        new { command = "keyframe.add", args = new { layer = $"{archetype}-glow-ring", property = "scale", from = 0.88, to = 1.04, startFrame = 0, endFrame = 60, easing = "easeInOutCubic" } },
        new { command = "keyframe.add", args = new { layer = $"{archetype}-glow-ring", property = "scale", from = 1.04, to = 0.88, startFrame = 60, endFrame = 120, easing = "easeInOutCubic" } },
    };
    var batchArgs = JsonSerializer.Serialize(
        new
        {
            archetype,
            width,
            height,
            fps = 60,
            brief,
            plan,
            commands = sceneCommands,
        },
        JsonSerializerOptions.Web);
    var batchResult = await studio.RunTool("effectcraft", "batch", batchArgs, ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 2), ct);

    var exportArgs = JsonSerializer.Serialize(
        new
        {
            command = "file.exportLottie",
            args = new { name = $"{archetype}-lottie", format = "lottie", fps = 60 },
        },
        JsonSerializerOptions.Web);
    var exportResult = await studio.RunTool("effectcraft", "command_run", exportArgs, ct);

    var qaArgs = JsonSerializer.Serialize(
        new { background = "#0D1117", format = "png", frame = 0, width, height },
        JsonSerializerOptions.Web);
    var qaResult = await studio.RunTool("effectcraft", "render_frame", qaArgs, ct);

    var allOk = !openResult.IsError && !compResult.IsError && !batchResult.IsError && !exportResult.IsError && !qaResult.IsError;
    var summary = $"Lottie {archetype} ready for \"{brief}\" ({width}x{height} @ 60fps). EffectCraft open_project: {(openResult.IsError ? "error" : "ok")}; comp.new: {(compResult.IsError ? "error" : "ok")}; batch: {(batchResult.IsError ? "error" : "ok")}; file.exportLottie: {(exportResult.IsError ? "error" : "ok")}; Dark-mode #0D1117 render_frame QA: {(qaResult.IsError ? "error" : "passed")}.";

    await Brain.Get<IResonanceField>().Observe(
        new KnotObservation(
            PrimaryKnotId: $"skill:intochat/lottie-creator:{archetype}",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: null,
            EnvironmentAnchor: "skill:intochat/lottie-creator",
            TiedKnotIds: ["knot:lottie", $"knot:lottie:{archetype}", "knot:effectcraft", "contract:artcraft.studio"],
            Embedding: null,
            OutcomeScore: allOk ? 1.0f : 0.25f,
            Summary: summary),
        ct);

    await orch.UpdateTask(new(IOrchestrator.MainTaskId, allOk ? TaskPhase.Completed : TaskPhase.Failed, DoneSteps: 4, Summary: summary), ct);
    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply("lottie-creator", summary, ct: ct);
}
