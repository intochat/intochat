using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Assistant;

public sealed record CapabilityGapAdvisory(
    bool HasGap,
    string[] MissingCapabilities,
    string? Guidance);

public sealed record CapabilityGapInstallProposal(
    string Trigger,
    string RecommendedPackageId,
    string DisplayName,
    string Reason,
    string[] RequestedPermissions,
    bool RequiresUserConsent = true)
{
    public string ToEmbedPayloadJson()
        => JsonSerializer.Serialize(this, CapabilityGapAdvisorJsonContext.Default.CapabilityGapInstallProposal);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CapabilityGapInstallProposal))]
[JsonSerializable(typeof(CapabilityGapInstallProposal[]))]
internal sealed partial class CapabilityGapAdvisorJsonContext : JsonSerializerContext;

public sealed class CapabilityGapAdvisor
{
    private static readonly FrozenDictionary<string, CapabilityGapInstallProposal> ExtensionProposals =
        new Dictionary<string, CapabilityGapInstallProposal>(StringComparer.OrdinalIgnoreCase)
        {
            [".step"] = new(".step", "intochat/cad-workbench", "CAD Workbench", "Inspect and edit STEP 3D CAD assemblies.", ["files.read", "files.write"]),
            [".iges"] = new(".iges", "intochat/cad-workbench", "CAD Workbench", "Inspect and convert IGES CAD geometry.", ["files.read", "files.write"]),
            [".dwg"] = new(".dwg", "intochat/cad-workbench", "CAD Workbench", "View and annotate DWG technical drawings.", ["files.read", "files.write"]),
            [".psd"] = new(".psd", "intochat/artcraft-raster", "ArtCraft Raster Studio", "Open and edit layered PSD documents.", ["files.read", "files.write"]),
            [".xlsx"] = new(".xlsx", "intochat/spreadsheet-engine", "Spreadsheet Engine", "Analyze and transform XLSX workbooks.", ["files.read", "files.write"]),
            [".parquet"] = new(".parquet", "intochat/data-parquet", "Parquet Analytics", "Query and inspect columnar Parquet datasets.", ["files.read"]),
            [".sbsar"] = new(".sbsar", "intochat/material-author", "Material Author", "Load and parameterize SBSAR procedural materials.", ["files.read"]),
            [".dng"] = new(".dng", "intochat/raw-photo-lab", "RAW Photo Lab", "Develop and grade DNG RAW photography.", ["files.read", "files.write"]),
            [".cr3"] = new(".cr3", "intochat/raw-photo-lab", "RAW Photo Lab", "Develop and grade Canon CR3 RAW photography.", ["files.read", "files.write"]),
            [".fcproj"] = new(".fcproj", "intochat/filmcraft-editor", "FilmCraft Video Editor", "Open and render FilmCraft timeline projects.", ["files.read", "files.write"]),
            [".idml"] = new(".idml", "intochat/layout-publisher", "Layout Publisher", "Edit IDML print and page-layout documents.", ["files.read", "files.write"]),
            [".glb"] = new(".glb", "intochat/mesh-3d-studio", "3D Mesh Studio", "Inspect and optimize GLB 3D mesh assets.", ["files.read", "files.write"]),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, CapabilityGapInstallProposal> CapabilityTokenProposals =
        new Dictionary<string, CapabilityGapInstallProposal>(StringComparer.OrdinalIgnoreCase)
        {
            ["cad"] = new("cad", "intochat/cad-workbench", "CAD Workbench", "Provides parametric CAD inspection and geometry tools.", ["files.read", "files.write"]),
            ["spreadsheet"] = new("spreadsheet", "intochat/spreadsheet-engine", "Spreadsheet Engine", "Provides formula evaluation and spreadsheet automation.", ["files.read", "files.write"]),
            ["3d-mesh"] = new("3d-mesh", "intochat/mesh-3d-studio", "3D Mesh Studio", "Provides 3D mesh viewing, rigging, and export tools.", ["files.read", "files.write"]),
            ["raw-photo"] = new("raw-photo", "intochat/raw-photo-lab", "RAW Photo Lab", "Provides non-destructive RAW image development.", ["files.read", "files.write"]),
            ["video-edit"] = new("video-edit", "intochat/filmcraft-editor", "FilmCraft Video Editor", "Provides timeline video editing and rendering.", ["files.read", "files.write"]),
            ["layout"] = new("layout", "intochat/layout-publisher", "Layout Publisher", "Provides multi-page typography and print layout tools.", ["files.read", "files.write"]),
            ["1password"] = new("1password", "intochat/connector-1password", "1Password Vault Connector", "Connects read-scoped secret lookup via 1Password.", ["secrets.read"]),
            ["salesforce"] = new("salesforce", "intochat/connector-salesforce", "Salesforce CRM Connector", "Syncs CRM accounts, opportunities, and activities.", ["crm.read", "crm.write"]),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public CapabilityGapAdvisory Evaluate(
        CognitivePreflightResult preflight,
        IReadOnlyCollection<string>? requiredCapabilities = null)
    {
        ArgumentNullException.ThrowIfNull(preflight);
        if (requiredCapabilities is null || requiredCapabilities.Count == 0)
        {
            return new CapabilityGapAdvisory(false, [], null);
        }

        var active = new HashSet<string>(preflight.ActiveSkillIds, StringComparer.OrdinalIgnoreCase);
        var missing = requiredCapabilities
            .Where(c => !string.IsNullOrWhiteSpace(c) && !active.Contains(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (missing.Length == 0)
        {
            return new CapabilityGapAdvisory(false, [], null);
        }

        var guidance = $"Missing active skills/capabilities for this turn: {string.Join(", ", missing)}.";
        return new CapabilityGapAdvisory(true, missing, guidance);
    }

    public CapabilityGapInstallProposal[] EvaluateProposals(
        IReadOnlyCollection<string>? fileNamesOrExtensions,
        IReadOnlyCollection<string>? capabilityTokens)
    {
        var results = new List<CapabilityGapInstallProposal>();
        var seenPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (fileNamesOrExtensions is { Count: > 0 })
        {
            foreach (var raw in fileNamesOrExtensions)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                var ext = trimmed.StartsWith('.') ? trimmed : Path.GetExtension(trimmed);
                if (!string.IsNullOrEmpty(ext)
                    && ExtensionProposals.TryGetValue(ext, out var proposal)
                    && seenPackages.Add(proposal.RecommendedPackageId))
                {
                    results.Add(proposal);
                }
            }
        }

        if (capabilityTokens is { Count: > 0 })
        {
            foreach (var raw in capabilityTokens)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var token = raw.Trim();
                if (CapabilityTokenProposals.TryGetValue(token, out var proposal)
                    && seenPackages.Add(proposal.RecommendedPackageId))
                {
                    results.Add(proposal);
                }
            }
        }

        return [.. results];
    }
}
