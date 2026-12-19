using System.Text.Json;
using IntoChat.OS.Release;

namespace IntoChat.OS.LocalSetup;

public static class PreflightRenderer
{
    public static void Render(PreflightReport report, int exitCode, bool json, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        if (json)
        {
            var document = new PreflightJsonReport(
                exitCode,
                report.GpuDetected,
                [.. report.Results.Select(static result => new PreflightJsonResult(
                    result.Id,
                    result.Status.ToString().ToUpperInvariant(),
                    result.Message,
                    result.Fix))]);
            output.WriteLine(JsonSerializer.Serialize(document, ReleaseJsonContext.Default.PreflightJsonReport));
            return;
        }

        foreach (var result in report.Results)
        {
            output.WriteLine($"[{result.Status.ToString().ToUpperInvariant()}] {result.Id}: {result.Message}");
            if (result.Fix is not null && result.Status != CheckStatus.Pass) { output.WriteLine($"  fix: {result.Fix}"); }
        }
    }
}
