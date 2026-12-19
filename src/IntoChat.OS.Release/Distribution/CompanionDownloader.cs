using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Retry;

namespace IntoChat.OS.Release.Distribution;

internal static class CompanionDownloader
{
    public const string CompanionHttpClientName = "IntoChat.OS.Release.Companions";

    private static readonly Lazy<IHttpClientFactory> FallbackFactory = new(BuildFallbackFactory);
    private static readonly ResiliencePipeline DownloadRetry = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            Delay = TimeSpan.FromMilliseconds(250),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>().Handle<IOException>(),
        })
        .Build();

    public static IHttpClientFactory DefaultFactory => FallbackFactory.Value;

    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith('#')) { continue; }
            var spaceIdx = rawLine.IndexOf(' ');
            if (spaceIdx <= 0) { continue; }

            var digest = rawLine[..spaceIdx].Trim().ToLowerInvariant();
            var fileName = Path.GetFileName(rawLine[(spaceIdx + 1)..].Trim().TrimStart('*'));
            if (digest.Length == 64 && !string.IsNullOrWhiteSpace(fileName))
            {
                map[fileName] = digest;
            }
        }

        return map;
    }

    public static void VerifySha256OrDeleteAndThrow(string filePath, string expectedSha256, string assetLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256);

        string actual;
        using (var fs = File.OpenRead(filePath))
        {
            actual = Convert.ToHexStringLower(SHA256.HashData(fs));
        }

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actual),
                Encoding.ASCII.GetBytes(expectedSha256.Trim().ToLowerInvariant())))
        {
            TryDeleteTempFile(filePath);
            throw new InvalidOperationException(
                $"SHA-256 verification failed for companion asset '{assetLabel}': expected '{expectedSha256.ToLowerInvariant()}', actual '{actual}'. Temp payload deleted.");
        }
    }

    public static async Task<string[]> DownloadVerifyAndStageAssetAsync(
        HttpClient client,
        CompanionAssetDescriptor asset,
        string stageDir,
        CancellationToken ct)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"intochat-companion-{Guid.NewGuid():N}-{asset.AssetFileName}");
        try
        {
            await DownloadRetry.ExecuteAsync(async token =>
            {
                using var resp = await client.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                await using var netStream = await resp.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                await using var fileStream = File.Create(tempFile);
                await netStream.CopyToAsync(fileStream, token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            VerifySha256OrDeleteAndThrow(tempFile, asset.ExpectedSha256, asset.AssetFileName);
            return await CompanionArchiveExtractor.ExtractVerifiedAssetAsync(tempFile, asset, stageDir, ct).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteTempFile(tempFile);
        }
    }

    private static IHttpClientFactory BuildFallbackFactory()
    {
        var services = new ServiceCollection();
        services.AddHttpClient(CompanionHttpClientName, static client =>
        {
            client.Timeout = TimeSpan.FromMinutes(2);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChat-OS-CompanionBootstrap/1.0");
        });
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path)) { File.Delete(path); }
        }
        catch (IOException ex)
        {
            Trace.TraceWarning("Could not clean up temporary companion file: {0}", ex.Message);
        }
    }
}
