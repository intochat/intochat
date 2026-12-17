#pragma warning disable ASPIREPIPELINES001
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Pipelines;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Distribution;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
        var payload = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        File.WriteAllText(path, payload + Environment.NewLine);
        return path;
    }
}
