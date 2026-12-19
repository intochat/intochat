using System.Collections.Concurrent;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Packages;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Kernel.AspireServer;

internal static class MarketplacePackageEndpoints
{
    public const string Route = "/api/marketplace/packages";
    public const int MaxRequestBytes = PackageManifest.MaxCasPackageBytes + (1024 * 1024);

    private static readonly ConcurrentDictionary<string, List<PackageCatalogEntry>> EntriesById = new(StringComparer.OrdinalIgnoreCase);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        _ = endpoints.MapGet(Route, HandleList);
        _ = endpoints.MapGet(Route + "/{id}/index.json", HandleVersionIndex);
        _ = endpoints.MapPost(Route, HandlePublishAsync);
    }

    private static IResult HandleList(HttpContext http)
    {
        var page = int.TryParse(http.Request.Query["page"], out var p) && p > 0 ? p : 1;
        var pageSize = int.TryParse(http.Request.Query["pageSize"], out var ps) && ps > 0 ? Math.Min(ps, 100) : 20;
        var filtered = FilterEntries(http.Request.Query["kind"].ToString(), http.Request.Query["platform"].ToString());
        var materialized = filtered.OrderByDescending(e => e.PublishedAtUtc).ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var skip = (page - 1) * pageSize;
        var slice = skip >= materialized.Length ? [] : materialized.Skip(skip).Take(pageSize).ToArray();
        return Results.Json(new PackageCatalogPage(slice, page, pageSize, materialized.Length), PackageJsonContext.Default.PackageCatalogPage);
    }

    private static IEnumerable<PackageCatalogEntry> FilterEntries(string kindFilter, string platformFilter)
    {
        IEnumerable<PackageCatalogEntry> filtered = SnapshotEntries();
        if (!string.IsNullOrWhiteSpace(kindFilter) && TryParseKind(kindFilter, out var kind))
        {
            filtered = filtered.Where(e => e.Kind == kind);
        }

        if (!string.IsNullOrWhiteSpace(platformFilter))
        {
            filtered = filtered.Where(e => e.Platforms.Length == 0
                || e.Platforms.Any(pl => string.Equals(pl, platformFilter, StringComparison.OrdinalIgnoreCase)));
        }

        return filtered;
    }

    private static IResult HandleVersionIndex(string id)
    {
        if (!EntriesById.TryGetValue(id, out var list)) { return Results.NotFound(); }
        string[] versions;
        lock (list) { versions = [.. list.Select(e => e.Version).Distinct(StringComparer.OrdinalIgnoreCase)]; }
        return Results.Json(new PackageVersionIndex(id, versions), PackageJsonContext.Default.PackageVersionIndex);
    }

    private static async Task<IResult> HandlePublishAsync(HttpContext http, CancellationToken ct)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = MaxRequestBytes;
        }

        if (http.Request.ContentLength > PackageManifest.MaxCasPackageBytes) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        var archiveBytes = await SkillBundleHttpValidator.ReadBoundedBodyAsync(http.Request.Body, PackageManifest.MaxCasPackageBytes, ct).ConfigureAwait(false);
        if (archiveBytes is null) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
        return IndexValidatedPackage(archiveBytes);
    }

    private static IResult IndexValidatedPackage(byte[] archiveBytes)
    {
        var validation = PackageArchiveValidator.ValidateArchive(archiveBytes);
        if (!validation.IsValid || validation.Manifest is not { } manifest)
        {
            return Results.BadRequest(validation.Error ?? "Package validation failed.");
        }

        var entry = new PackageCatalogEntry(
            manifest.Id, manifest.Kind, manifest.Version, manifest.Publisher.Account,
            manifest.Title ?? manifest.Id, manifest.Description ?? string.Empty,
            manifest.Compatibility?.Platforms ?? [], validation.ContentSha256 ?? string.Empty,
            archiveBytes.LongLength, DateTimeOffset.UtcNow);
        var bucket = EntriesById.GetOrAdd(manifest.Id, static _ => []);
        lock (bucket)
        {
            _ = bucket.RemoveAll(e => string.Equals(e.Version, manifest.Version, StringComparison.OrdinalIgnoreCase));
            bucket.Add(entry);
        }

        return Results.Json(entry, PackageJsonContext.Default.PackageCatalogEntry);
    }

    private static PackageCatalogEntry[] SnapshotEntries()
    {
        var list = new List<PackageCatalogEntry>();
        foreach (var bucket in EntriesById.Values) { lock (bucket) { list.AddRange(bucket); } }
        return [.. list];
    }

    private static bool TryParseKind(string value, out PackageKind kind)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "skill-set": case "skillset": kind = PackageKind.SkillSet; return true;
            case "knowledge-bundle": case "knowledgebundle": kind = PackageKind.KnowledgeBundle; return true;
            case "agent-app": case "agentapp": kind = PackageKind.AgentApp; return true;
            case "sandbox-tool": case "sandboxtool": kind = PackageKind.SandboxTool; return true;
            case "composite": kind = PackageKind.Composite; return true;
            default: kind = default; return false;
        }
    }
}
