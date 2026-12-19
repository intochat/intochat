using System.Text.Json;
using IntoChat.OS.Modules.AI.Perception;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal sealed record OracleSpec(
    string? ExpectedAction,
    string? FallbackAction,
    string? ForbiddenAction,
    string[] CandidateActions,
    bool RequireOfficialDocs,
    int BaselineTokens,
    string? SlotCommand,
    string? ImagePath);

internal sealed record EvaluatedEpisodeResult(
    EpisodeVerdict Verdict,
    EntityPerceptionVector Perception,
    string? ExpectedAction,
    string? ChosenAction = null);

internal static class TrainingGymSpecParser
{
    public static OracleSpec Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) { return Empty(); }
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return Empty(); }
            return ReadObjectSpec(doc.RootElement);
        }
        catch (JsonException)
        {
            return Empty();
        }
    }

    public static string ResolveImageTarget(CurriculumEpisode episode, OracleSpec oracle)
    {
        if (!string.IsNullOrWhiteSpace(oracle.ImagePath) && File.Exists(oracle.ImagePath)) { return oracle.ImagePath; }
        if (!string.IsNullOrWhiteSpace(episode.ProjectSlug) && File.Exists(episode.ProjectSlug)) { return episode.ProjectSlug; }
        return EntityPerceptionService.ExtractImageSource(episode.Prompt) ?? episode.Prompt;
    }

    private static OracleSpec Empty() => new(null, null, null, [], false, 0, null, null);

    private static OracleSpec ReadObjectSpec(JsonElement root)
    {
        var expected = TryGetJsonProperty(root, "expectedAction", "ExpectedAction", out var ep) ? ep.GetString() : null;
        var fallback = TryGetJsonProperty(root, "fallbackAction", "FallbackAction", out var fp) ? fp.GetString() : null;
        var forbidden = TryGetJsonProperty(root, "forbiddenAction", "ForbiddenAction", out var fbp) ? fbp.GetString() : null;
        var reqDocs = TryGetJsonProperty(root, "requireOfficialDocs", "RequireOfficialDocs", out var dp) && dp.ValueKind == JsonValueKind.True;
        var baselineTokens = TryGetJsonProperty(root, "baselineTokens", "BaselineTokens", out var bp) && bp.TryGetInt32(out var bt) ? bt : 0;
        var slotCmd = TryGetJsonProperty(root, "slotCommand", "SlotCommand", out var sp) ? sp.GetString() : null;
        var imagePath = TryGetJsonProperty(root, "imagePath", "ImagePath", out var ip) ? ip.GetString() : (TryGetJsonProperty(root, "path", "Path", out var pp) ? pp.GetString() : null);

        var candidates = ReadCandidateActions(root, expected);
        return new OracleSpec(expected, fallback, forbidden, candidates, reqDocs, baselineTokens, slotCmd, imagePath);
    }

    private static string[] ReadCandidateActions(JsonElement root, string? expected)
    {
        var list = new List<string>();
        if (TryGetJsonProperty(root, "candidateActions", "CandidateActions", out var cp) && cp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in cp.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s) { list.Add(s); }
            }
        }

        if (!string.IsNullOrWhiteSpace(expected) && !list.Contains(expected, StringComparer.Ordinal)) { list.Add(expected); }
        return [.. list];
    }

    private static bool TryGetJsonProperty(JsonElement root, string camelName, string pascalName, out JsonElement value)
        => root.TryGetProperty(camelName, out value) || root.TryGetProperty(pascalName, out value);
}
