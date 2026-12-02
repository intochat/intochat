using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

// @motion-director: video cuts, grading, audio/3D cues via FilmCraft, EffectCraft, SoundCraft, and SolidCraft.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("motion-director" or "motion"))
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Launch trailer cut and grade" : routed.Text.Trim();
    var conversation = Brain.Get<IConversation>(IConversation.KeyOf(routed.Id));
    var engine = Brain.Get<IArtCraftEngine>("apps/artcraft-engine");

    var cutOutcome = await engine.Execute("filmcraft", "timeline.razor", "{\"timecode\":\"00:00:03:12\",\"track\":\"V1\"}", "/work/launch-trailer.fcproj", "mcp");
    var gradeOutcome = await engine.Execute("filmcraft", "color.lumetri.auto", "{\"temperature\":8,\"contrast\":14}", "/work/launch-trailer.fcproj", "mcp");
    var audioOutcome = await engine.Execute("soundcraft", "audio.masterLufs", "{\"targetLufs\":-14.0}", "/work/podcast-ep1.scproj", "mcp");
    var sceneOutcome = await engine.Execute("solidcraft", "scene.subdivideAndExportGltf", "{\"subdivisionLevels\":2}", "/work/product-scene.glb", "mcp");

    await conversation.PostReply(
        "motion-director",
        $"Motion deliverables prepared for \"{brief}\": Cut ({cutOutcome.CommandId}), Grade ({gradeOutcome.CommandId}), Audio ({audioOutcome.OutputDocument}), 3D Cue ({sceneOutcome.OutputDocument}).",
        ct: ct);
}
