using System.Net;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.AI.Manifests;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class NoHallucinatedManifestHashesFacts
{
    private static readonly string[] BannedPlaceholderRuns =
    [
        "01234567",
        "a1b2c3d4",
        "1f2e3d4c",
        "9e8d7c6b",
        "2c4d6e8f",
        "3a9b7c4d",
        "4b7f8c9a",
        "8a2f4c6e",
    ];

    [Fact]
    public void Manifest_commit_shas_and_sha256_are_never_sequential_placeholders()
    {
        foreach (var manifest in OfficialModelCatalog.All)
        {
            foreach (var artifact in manifest.Artifacts)
            {
                AssertNotHallucinated(
                    $"{manifest.Id.Value}/{artifact.FileName}",
                    artifact.Sha256,
                    artifact.DownloadUri);
            }
        }

        foreach (var spec in LlamaCppModels.Catalog.Values)
        {
            AssertNotHallucinated(
                $"LlamaCpp:{spec.Id.Value}/{spec.Weights.FileName}",
                spec.Weights.Sha256 ?? string.Empty,
                spec.Weights.Url);
            if (spec.Mmproj is not null)
            {
                AssertNotHallucinated(
                    $"LlamaCpp:{spec.Id.Value}/{spec.Mmproj.FileName}",
                    spec.Mmproj.Sha256 ?? string.Empty,
                    spec.Mmproj.Url);
            }
        }
    }

    [Fact]
    public void Snowflake_arctic_embed_includes_tokenizer_artifact()
    {
        var artifacts = OfficialModelCatalog.SnowflakeArcticEmbedMv2.Artifacts;
        Assert.Contains(artifacts, static a => string.Equals(a.FileName, "arctic_embed_m_v2_int8.onnx", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(artifacts, static a =>
            a.FileName.Equals("tokenizer.json", StringComparison.OrdinalIgnoreCase)
            || a.FileName.Equals("vocab.txt", StringComparison.OrdinalIgnoreCase)
            || a.FileName.Equals("tokenizer.model", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task All_official_model_catalog_urls_return_http_200_when_live_verification_enabled()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("INTOCHAT_VERIFY_LIVE_URLS"), "1", StringComparison.Ordinal))
        {
            return;
        }

        using var handler = new HttpClientHandler { AllowAutoRedirect = true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChat-CatalogVerifier/1.11");

        var artifacts = OfficialModelCatalog.All
            .SelectMany(static m => m.Artifacts.Select(a => (Manifest: m, Artifact: a)))
            .ToArray();

        Assert.NotEmpty(artifacts);

        var failures = new List<string>();
        foreach (var (manifest, artifact) in artifacts)
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, artifact.DownloadUri);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                failures.Add($"{manifest.Id.Value}/{artifact.FileName}: HTTP {(int)response.StatusCode} ({artifact.DownloadUri})");
                continue;
            }

            if (artifact.Bytes > 0 && response.Content.Headers.ContentLength is { } contentLength && contentLength != artifact.Bytes)
            {
                failures.Add($"{manifest.Id.Value}/{artifact.FileName}: Content-Length {contentLength} != manifest {artifact.Bytes}");
            }
        }

        Assert.True(failures.Count == 0, $"Live URL verification failed for {failures.Count}/{artifacts.Length} artifacts:\n" + string.Join('\n', failures));
    }

    private static void AssertNotHallucinated(string label, string sha256, Uri downloadUri)
    {
        Assert.False(string.IsNullOrWhiteSpace(sha256), $"{label} must have a non-empty SHA-256.");
        Assert.True(sha256.Length >= 12, $"{label} SHA-256 is unexpectedly short.");

        foreach (var bad in BannedPlaceholderRuns)
        {
            Assert.DoesNotContain(bad, sha256, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(bad, downloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        }

        // Commit SHA in URL must never be a lazy prefix of the artifact's own file SHA-256.
        Assert.DoesNotContain(sha256[..12], downloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
    }
}
