using System.Collections.Concurrent;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Packages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Kernel.AspireServer;

/// <summary>
/// Maps the unified online package catalog endpoints:
/// <c>GET /api/marketplace/packages</c> (pagination, <c>kind</c> and <c>platform</c> filters),
/// <c>GET /api/marketplace/packages/{id}/index.json</c> (version index), and
/// <c>POST /api/marketplace/packages</c> (fail-closed archive verification and indexing).
/// </summary>
internal static class MarketplacePackageEndpoints
{
    public const string Route = "/api/marketplace/packages";
    public const int MaxRequestBytes = PackageManifest.MaxCasPackageBytes + (1024 * 1024);

    private static readonly ConcurrentDictionary<string, List<PackageCatalogEntry>> EntriesById = new(StringComparer.OrdinalIgnoreCase);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(Route, (HttpContext http) =>
        {
            var page = int.TryParse(http.Request.Query["page"], out var p) && p > 0 ? p : 1;
            var pageSize = int.TryParse(http.Request.Query["pageSize"], out var ps) && ps > 0 ? Math.Min(ps, 100) : 20;
            var kindFilter = http.Request.Query["kind"].ToString();
            var platformFilter = http.Request.Query["platform"].ToString();

            var all = SnapshotEntries();
            IEnumerable<PackageCatalogEntry> filtered = all;

            if (!string.IsNullOrWhiteSpace(kindFilter) && TryParseKind(kindFilter, out var kind))
            {
                filtered = filtered.Where(e => e.Kind == kind);
            }

            if (!string.IsNullOrWhiteSpace(platformFilter))
            {
                filtered = filtered.Where(e => e.Platforms.Length == 0
                    || e.Platforms.Any(pl => string.Equals(pl, platformFilter, StringComparison.OrdinalIgnoreCase)));
            }

            var materialized = filtered
                .OrderByDescending(e => e.PublishedAtUtc)
                .ThenBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var skip = (page - 1) * pageSize;
            var slice = skip >= materialized.Length
                ? []
                : materialized.Skip(skip).Take(pageSize).ToArray();

            var result = new PackageCatalogPage(slice, page, pageSize, materialized.Length);
            return Results.Json(result, PackageJsonContext.Default.PackageCatalogPage);
        });

        endpoints.MapGet(Route + "/{id}/index.json", (string id) =>
        {
            if (!EntriesById.TryGetValue(id, out var list))
            {
                return Results.NotFound();
            }

            string[] versions;
            lock (list)
            {
                versions = [.. list.Select(e => e.Version).Distinct(StringComparer.OrdinalIgnoreCase)];
            }

            return Results.Json(new PackageVersionIndex(id, versions), PackageJsonContext.Default.PackageVersionIndex);
        });

        endpoints.MapPost(Route, async (HttpContext http, CancellationToken ct) =>
        {
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
            {
                bodyLimit.MaxRequestBodySize = MaxRequestBytes;
            }

            if (http.Request.ContentLength is { } len && len > PackageManifest.MaxCasPackageBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            using var buffer = new MemoryStream();
            var scratch = new byte[64 * 1024];
            long totalRead = 0;
            int read;
            while ((read = await http.Request.Body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > PackageManifest.MaxCasPackageBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                buffer.Write(scratch, 0, read);
            }

            var archiveBytes = buffer.ToArray();
            var validation = PackageArchiveValidator.ValidateArchive(archiveBytes);
            if (!validation.IsValid || validation.Manifest is null)
            {
                return Results.BadRequest(validation.Error ?? "Package validation failed.");
            }

            var manifest = validation.Manifest;
            var entry = new PackageCatalogEntry(
                Id: manifest.Id,
                Kind: manifest.Kind,
                Version: manifest.Version,
                Publisher: manifest.Publisher.Account,
                Title: manifest.Title ?? manifest.Id,
                Description: manifest.Description ?? "",
                Platforms: manifest.Compatibility?.Platforms ?? [],
                Sha256: validation.ContentSha256 ?? "",
                SizeBytes: archiveBytes.LongLength,
                PublishedAtUtc: DateTimeOffset.UtcNow);

            var bucket = EntriesById.GetOrAdd(manifest.Id, static _ => []);
            lock (bucket)
            {
                bucket.RemoveAll(e => string.Equals(e.Version, manifest.Version, StringComparison.OrdinalIgnoreCase));
                bucket.Add(entry);
            }

            return Results.Json(entry, PackageJsonContext.Default.PackageCatalogEntry);
        });
    }

    private static PackageCatalogEntry[] SnapshotEntries()
    {
        var list = new List<PackageCatalogEntry>();
        foreach (var bucket in EntriesById.Values)
        {
            lock (bucket)
            {
                list.AddRange(bucket);
            }
        }

        return [.. list];
    }

    private static bool TryParseKind(string value, out PackageKind kind)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "skill-set":
            case "skillset":
                kind = PackageKind.SkillSet;
                return true;
            case "knowledge-bundle":
            case "knowledgebundle":
                kind = PackageKind.KnowledgeBundle;
                return true;
            case "agent-app":
            case "agentapp":
                kind = PackageKind.AgentApp;
                return true;
            case "sandbox-tool":
            case "sandboxtool":
                kind = PackageKind.SandboxTool;
                return true;
            case "composite":
                kind = PackageKind.Composite;
                return true;
            default:
                kind = default;
                return false;
        }
    }
}
