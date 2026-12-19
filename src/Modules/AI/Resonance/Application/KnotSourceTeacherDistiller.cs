using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static partial class KnotSourceTeacherDistiller
{
    public static async Task<int> DistillAsync(
        IBrainMindHost mind, BrainId brain, IChatClient? teacher,
        List<(string RelPath, string Preview, int Score)> candidateSamples, string? focusTopic, ILogger? logger, CancellationToken ct)
    {
        if (teacher is null || candidateSamples.Count == 0) { return 0; }
        var samples = candidateSamples.OrderByDescending(static s => s.Score).ThenBy(static s => s.RelPath, StringComparer.Ordinal).Select(static s => (s.RelPath, s.Preview)).ToArray();
        var prompt = BuildPrompt(samples, focusTopic);
        try
        {
            var resp = await teacher.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(false);
            var raw = resp.Text?.Trim();
            if (string.IsNullOrWhiteSpace(raw)) { return 0; }
            var start = raw.IndexOf('[');
            var end = raw.LastIndexOf(']');
            if (start < 0 || end <= start) { return 0; }

            using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
            return await ObserveDistilledElementsAsync(mind, brain, doc.RootElement, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { DistillationSkipped(logger, ex); }
            return 0;
        }
    }

    public static int ScoreSampleForTeacherDistillation(string relPath, string? focusTopic = null)
    {
        if (string.IsNullOrWhiteSpace(relPath)) { return 0; }
        var fileName = Path.GetFileName(relPath);
        if (fileName.StartsWith('.')) { return 0; }
        var ext = Path.GetExtension(fileName);
        var score = ext.ToLowerInvariant() switch
        {
            ".cs" => 40,
            ".dart" => 28,
            ".feature" => 24,
            ".md" when string.Equals(fileName, "CLAUDE.md", StringComparison.OrdinalIgnoreCase) => 55,
            ".md" => 12,
            ".slnx" or ".csproj" => 10,
            _ => 4,
        };

        if (relPath.Contains("/Contracts/", StringComparison.OrdinalIgnoreCase)) { score += 45; }
        if (fileName.EndsWith("Facts.cs", StringComparison.Ordinal) && relPath.Contains("Architecture", StringComparison.OrdinalIgnoreCase)) { score += 42; }
        else if (fileName.EndsWith("Neuron.cs", StringComparison.Ordinal) || fileName.EndsWith("Aggregate.cs", StringComparison.Ordinal)) { score += 35; }
        else if (fileName.StartsWith('I') && ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) && fileName.Length > 2 && char.IsUpper(fileName[1])) { score += 30; }
        if (!string.IsNullOrWhiteSpace(focusTopic) && relPath.Contains(focusTopic.Trim(), StringComparison.OrdinalIgnoreCase)) { score += 80; }
        return score;
    }

    public static void UpsertTopSample(List<(string RelPath, string Preview, int Score)> candidates, (string RelPath, string Preview, int Score) item, int maxCapacity)
    {
        if (candidates.Count < maxCapacity) { candidates.Add(item); return; }
        var minIndex = 0;
        for (var i = 1; i < candidates.Count; i++) { if (candidates[i].Score < candidates[minIndex].Score) { minIndex = i; } }
        if (item.Score > candidates[minIndex].Score) { candidates[minIndex] = item; }
    }

    private static string BuildPrompt(IReadOnlyList<(string RelPath, string Preview)> samples, string? focusTopic)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Distill atomic Zettel-Knots from raw files in ASD-STE100 English.");
        sb.AppendLine("Rules: 1 atomic concept per item, active voice, <= 20 words, one term per concept, zero filler.");
        if (!string.IsNullOrWhiteSpace(focusTopic)) { sb.AppendLine($"Focus topic: {focusTopic}"); }
        sb.AppendLine("Return ONLY JSON array: [{\"knotId\":\"zettel:...\",\"summary\":\"...\",\"tiedTokens\":[\"...\"],\"refPath\":\"...\"}]");
        foreach (var (relPath, preview) in samples) { sb.AppendLine($"--- {relPath} ---").AppendLine(preview); }
        return sb.ToString();
    }

    private static async Task<int> ObserveDistilledElementsAsync(IBrainMindHost mind, BrainId brain, JsonElement array, CancellationToken ct)
    {
        var count = 0;
        foreach (var elem in array.EnumerateArray())
        {
            var knotId = elem.TryGetProperty("knotId", out var kEl) ? kEl.GetString() : null;
            var summary = elem.TryGetProperty("summary", out var sEl) ? sEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(knotId) || string.IsNullOrWhiteSpace(summary)) { continue; }
            var tied = CollectTiedTokens(elem);
            _ = await mind.ObserveKnotAsync(brain, new KnotObservation(knotId.Trim(), KnotModality.Text, null, "ingest/teacher", tied, OutcomeScore: 1.05f, Summary: summary.Trim()), ct).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private static string[] CollectTiedTokens(JsonElement elem)
    {
        var tied = new List<string>();
        if (elem.TryGetProperty("refPath", out var rEl) && rEl.GetString() is { Length: > 0 } refPath) { tied.Add($"ref:{refPath}"); }
        if (elem.TryGetProperty("tiedTokens", out var tArr) && tArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tArr.EnumerateArray())
            {
                if (t.GetString() is { Length: > 0 } tv) { tied.Add($"knot:{tv.Trim().ToLowerInvariant()}"); }
            }
        }

        return [.. tied.Distinct(StringComparer.Ordinal)];
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Teacher Zettel-Knot distillation skipped.")]
    private static partial void DistillationSkipped(ILogger logger, Exception ex);
}
