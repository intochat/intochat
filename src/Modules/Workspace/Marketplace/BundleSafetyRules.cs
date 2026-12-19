using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Apps;

internal static partial class BundleSafetyRules
{
    private static readonly string[] PrivateTranscriptMarkers = ["User: ", "Reply: ", "Assistant: ", "[Transcript]", "conversations/"];

    private static readonly string[] BannedScriptApis =
    [
        "System.IO.File", "System.IO.Directory", "System.IO.FileStream", "System.Diagnostics.Process",
        "System.Net.Http", "System.Net.Sockets", "System.Reflection.Emit", "System.Runtime.InteropServices.Marshal",
        "DllImport", "LibraryImport", "Assembly.Load", "Environment.GetEnvironmentVariable",
        "IGrainFactory", "SiloNeurons", "unsafe ",
    ];

    private static readonly (string ConcreteSymbol, string PreferredContract)[] ConcreteAdapterPreferences =
    [
        ("IArtCraftStudio", "IRasterCanvasEntity (entity.canvas.raster)"),
        ("IGitHubRepo", "ISourceControlEntity (entity.vcs)"),
        ("IWebSearch", "IDocumentationEntity (entity.docs.official)"),
        ("IMcpToolConnection", "an [EntityContract] facade (IDocumentationEntity / ISourceControlEntity / IRasterCanvasEntity)"),
    ];

    public static void ScanText(string fieldLabel, string? text, List<string> findings)
    {
        if (string.IsNullOrWhiteSpace(text)) { return; }
        foreach (var marker in PrivateTranscriptMarkers)
        {
            if (text.Contains(marker, StringComparison.Ordinal))
            {
                findings.Add($"{fieldLabel}: contains private transcript/conversation leak marker '{marker}'.");
            }
        }
        if (WindowsHomePathRegex().IsMatch(text) || UnixHomePathRegex().IsMatch(text) || FileUriRegex().IsMatch(text))
        {
            findings.Add($"{fieldLabel}: contains local filesystem home/absolute path leak.");
        }
        if (EmailRegex().IsMatch(text)) { findings.Add($"{fieldLabel}: contains email address PII leak."); }
        if (SecretTokenRegex().IsMatch(text) || AssignmentSecretRegex().IsMatch(text))
        {
            findings.Add($"{fieldLabel}: contains potential secret/API token/private-key leak.");
        }
    }

    public static void ScanScript(ExperienceBehaviorScript script, string[] requiredContracts, List<string> findings)
    {
        var label = $"script:{script.ScriptId}";
        var src = script.Source ?? string.Empty;
        ScanText(label, src, findings);
        foreach (var banned in BannedScriptApis)
        {
            if (src.Contains(banned, StringComparison.Ordinal))
            {
                findings.Add($"{label}: forbidden host/unsafe API '{banned}' detected.");
            }
        }
        foreach (var (concrete, preferred) in ConcreteAdapterPreferences)
        {
            if (src.Contains(concrete, StringComparison.Ordinal)
                && !requiredContracts.Any(static c => c.StartsWith("entity.", StringComparison.OrdinalIgnoreCase)))
            {
                findings.Add($"{label}: uses concrete adapter '{concrete}'; prefer universal [EntityContract] {preferred}.");
            }
        }
    }

    public static bool HasValidFeatureHeaders(string content)
        => FeatureHeaderRegex().IsMatch(content) && ScenarioHeaderRegex().IsMatch(content);

    [GeneratedRegex(@"(?i)(?:[A-Za-z]:\\Users\\|\\\\[A-Za-z0-9._-]+\\|C:\\ProgramData\\)", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsHomePathRegex();

    [GeneratedRegex(@"(?:/home/[A-Za-z0-9._-]+/|/Users/[A-Za-z0-9._-]+/|/root/)", RegexOptions.CultureInvariant)]
    private static partial Regex UnixHomePathRegex();

    [GeneratedRegex(@"(?i)file:///", RegexOptions.CultureInvariant)]
    private static partial Regex FileUriRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?:sk-[A-Za-z0-9_-]{12,}|ghp_[A-Za-z0-9]{12,}|gho_[A-Za-z0-9]{12,}|github_pat_[A-Za-z0-9_]{12,}|AIza[0-9A-Za-z_-]{16,}|AKIA[0-9A-Z]{16}|xox[baprs]-[0-9A-Za-z-]+|-----BEGIN [A-Z ]*PRIVATE KEY-----|PIN_VAULT_WRAP|Bearer\s+[A-Za-z0-9._-]{16,})", RegexOptions.CultureInvariant)]
    private static partial Regex SecretTokenRegex();

    [GeneratedRegex(@"(?i)(?:api[_-]?key|secret[_-]?key|password|access[_-]?token|client[_-]?secret)\s*[:=]\s*['""][^'""]{8,}['""]", RegexOptions.CultureInvariant)]
    private static partial Regex AssignmentSecretRegex();

    [GeneratedRegex(@"(?m)^\s*Feature\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FeatureHeaderRegex();

    [GeneratedRegex(@"(?m)^\s*Scenario(?:\s+Outline)?\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex ScenarioHeaderRegex();
}
