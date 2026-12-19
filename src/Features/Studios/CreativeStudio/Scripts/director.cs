using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;

// @creative-director: decomposes campaign briefs via ILLM and dispatches disjoint specialist tracks.
HashSet<string> allowedSpecialists = new(["brand-designer", "motion-director", "deck-producer"], StringComparer.OrdinalIgnoreCase);
HashSet<string> seenEntries = new(StringComparer.Ordinal);
const string PlanSchema = """{"type":"object","properties":{"summary":{"type":"string"},"tracks":{"type":"array","items":{"type":"object","properties":{"specialist":{"type":"string"},"brief":{"type":"string"}}}}}}""";

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("intochat/creative-studio" or "into-chat/creative-studio" or "creative-studio" or "creative-director")) { continue; }
    if (!string.IsNullOrWhiteSpace(routed.EntryId.Value) && !seenEntries.Add($"{routed.Id.Value}:{routed.EntryId.Value}")) { continue; }

    var brief = string.IsNullOrWhiteSpace(routed.Text) ? "Create an integrated multi-channel creative campaign." : routed.Text.Trim();
    var planJson = await Brain.Get<ILLM>().ClassifyJson(
        $"Decompose this creative brief into specialist assignments (brand-designer, motion-director, deck-producer): {brief}",
        PlanSchema,
        "You are @creative-director. Return JSON with summary and tracks for brand-designer, motion-director, deck-producer.",
        cancellationToken: ct);

    var (summary, tracks) = ParsePlan(planJson, brief, allowedSpecialists);
    foreach (var (specialist, trackBrief) in tracks)
    {
        await Brain.Publish(new ExperienceRequestRouted(routed.Id, routed.EntryId, specialist, trackBrief), ct);
    }

    await Brain.Get<IConversation>(IConversation.KeyOf(routed.Id)).PostReply("creative-director", summary, ct: ct);
}

static (string Summary, List<(string Specialist, string Brief)> Tracks) ParsePlan(
    string rawJson, string brief, HashSet<string> allowed)
{
    var tracks = new List<(string Specialist, string Brief)>();
    var summary = $"Decomposed creative brief \"{brief}\" into 3 specialist tracks (@brand-designer, @motion-director, @deck-producer).";
    try
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawJson) ? "{}" : rawJson);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            if (doc.RootElement.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString()))
                { summary = s.GetString()!.Trim(); }

            if (doc.RootElement.TryGetProperty("tracks", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in arr.EnumerateArray())
                {
                    var sp = item.TryGetProperty("specialist", out var spEl) ? spEl.GetString()?.Trim().TrimStart('@').ToLowerInvariant() : null;
                    var tb = item.TryGetProperty("brief", out var tbEl) ? tbEl.GetString()?.Trim() : null;
                    if (!string.IsNullOrWhiteSpace(sp) && allowed.Contains(sp) && seen.Add(sp))
                        { tracks.Add((sp, string.IsNullOrWhiteSpace(tb) ? brief : tb)); }
                }
            }
        }
    }
    catch (JsonException) { tracks.Clear(); }

    if (tracks.Count == 0)
        { tracks.AddRange([("brand-designer", $"[Visual Identity] {brief}"), ("motion-director", $"[Motion & Audio] {brief}"), ("deck-producer", $"[Executive Deck] {brief}")]); }

    return (summary, tracks);
}
