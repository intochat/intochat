using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

// @motion-director: generates storyboard beats via ILLM and directs FilmCraft, SoundCraft, and SolidCraft outputs.
await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not "motion-director")
    {
        continue;
    }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Launch trailer cut and grade" : routed.Text.Trim();
    var storyboard = await Brain.Get<ILLM>().Ask(
        $"Draft a 3-beat storyboard with cut timing, warm Lumetri grade, and audio mastering cue for: {brief}",
        "You are @motion-director. Keep pacing crisp with warm film grade (#C96442 / #D97706).",
        cancellationToken: ct);

    var engine = Brain.Get<IArtCraftEngine>("apps/artcraft-engine");
    var cutParams = JsonSerializer.Serialize(
        new { timecode = "00:00:03:12", track = "V1", accent = "#D97706", storyboard },
        JsonSerializerOptions.Web);

    var cutOutcome = await engine.Execute("filmcraft", "timeline.razor", cutParams, "/work/launch-trailer.fcproj", "mcp");
    var gradeOutcome = await engine.Execute("filmcraft", "color.lumetri.auto", "{\"temperature\":12,\"contrast\":14,\"accent\":\"#D97706\"}", "/work/launch-trailer.fcproj", "mcp");
    var audioOutcome = await engine.Execute("soundcraft", "audio.masterLufs", "{\"targetLufs\":-14.0}", "/work/podcast-ep1.scproj", "mcp");
    var sceneOutcome = await engine.Execute("solidcraft", "scene.subdivideAndExportGltf", "{\"subdivisionLevels\":2}", "/work/product-scene.glb", "mcp");

    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply(
        "motion-director",
        $"Motion deliverables prepared for \"{brief}\" ({storyboard}): Cut ({cutOutcome.CommandId}), Grade ({gradeOutcome.CommandId}), Audio ({audioOutcome.OutputDocument}), 3D Cue ({sceneOutcome.OutputDocument}).",
        ct: ct);
}
