using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Aspire.Hosting;

public sealed record CandidateVerificationReport(
    bool Passed,
    string Summary,
    string CandidateUrl,
    int CandidateScore,
    int BaselineScore,
    int CandidateKnotCount,
    int BaselineKnotCount,
    string[] Steps,
    string[] Warnings);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(CandidateVerificationReport))]
internal sealed partial class CandidateReportJsonContext : JsonSerializerContext;

public static class CandidateReport
{
    public static string Directory(string repoRoot) => Path.Combine(repoRoot, "artifacts", "candidate-verification");

    public static string Write(string repoRoot, CandidateVerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(report);
        var dir = Directory(repoRoot);
        System.IO.Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "report.json");
        var payload = JsonSerializer.Serialize(report, CandidateReportJsonContext.Default.CandidateVerificationReport);
        File.WriteAllText(path, payload + Environment.NewLine);
        return path;
    }
}
