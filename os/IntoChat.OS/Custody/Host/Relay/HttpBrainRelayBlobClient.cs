using IntoChat.Sdk.Identity.Relay;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace IntoChat.Invocation;

internal sealed class HttpBrainRelayBlobClient(
    HttpClient http,
    string basePrefix,
    Func<HttpRequestMessage, CancellationToken, ValueTask>? authorize,
    BrainRelayClientOptions options)
{
    private const string BlobsPath = "/circle/v1/brains/blobs";
    private const string BlobsPrefix = "/circle/v1/brains/blobs/";

    public async Task<BrainBlobUploadResult> UploadAsync(ReadOnlyMemory<byte> ciphertext, IReadOnlyList<BrainId> recipients, CancellationToken ct)
    {
        var normalized = ValidateUpload(ciphertext, recipients);
        var bytes = ciphertext.ToArray();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(basePrefix + BlobsPath)) { Content = content };
        request.Headers.TryAddWithoutValidation(options.RecipientsHeaderName, string.Join(',', normalized));
        request.Headers.TryAddWithoutValidation(options.ContentSha256HeaderName, sha256);
        if (authorize is not null) { await authorize(request, ct).ConfigureAwait(false); }

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync(BrainStreamJsonContext.Default.BrainBlobUploadResult, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("Relay response contained a null BrainBlobUploadResult.");
        if (!string.Equals(result.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException("Relay returned a blob SHA-256 digest that does not match the uploaded ciphertext.");
        }
        return result;
    }

    public async Task<BrainBlobDownloadResult?> DownloadAsync(string blobId, string? expectedSha256, CancellationToken ct)
    {
        if (!BrainBlobLimits.IsValidBlobId(blobId))
        {
            throw new ArgumentException("blobId must be a non-empty alphanumeric/dash/underscore identifier within bounds.", nameof(blobId));
        }
        if (expectedSha256 is not null && !FriendCodeBundleSigner.IsLowercaseSha256Hex(expectedSha256))
        {
            throw new ArgumentException("expectedSha256 must be a 64-character lowercase hex SHA-256 digest.", nameof(expectedSha256));
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(basePrefix + BlobsPrefix + Uri.EscapeDataString(blobId)));
        if (authorize is not null) { await authorize(request, ct).ConfigureAwait(false); }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) { return null; }
        response.EnsureSuccessStatusCode();
        var ciphertext = await ReadBoundedBytesAsync(response, ct).ConfigureAwait(false);
        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(ciphertext));
        VerifyDigests(response, actualSha256, expectedSha256);
        return new BrainBlobDownloadResult(ciphertext, actualSha256);
    }

    private static string[] ValidateUpload(ReadOnlyMemory<byte> ciphertext, IReadOnlyList<BrainId> recipients)
    {
        if (ciphertext.IsEmpty || ciphertext.Length > BrainBlobLimits.MaxBodyBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(ciphertext), ciphertext.Length, $"Blob ciphertext must be between 1 and {BrainBlobLimits.MaxBodyBytes} bytes.");
        }
        ArgumentNullException.ThrowIfNull(recipients);
        if (recipients.Count == 0 || recipients.Count > BrainBlobLimits.MaxRecipients)
        {
            throw new ArgumentOutOfRangeException(nameof(recipients), recipients.Count, $"Blob upload requires between 1 and {BrainBlobLimits.MaxRecipients} recipients.");
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new string[recipients.Count];
        for (var i = 0; i < recipients.Count; i++)
        {
            var id = recipients[i].Value?.Trim() ?? string.Empty;
            if (id.Length == 0 || id.Length > BrainBlobLimits.MaxRecipientBrainIdLength || id.Contains(',', StringComparison.Ordinal) || !seen.Add(id))
            {
                throw new ArgumentException($"Invalid or duplicate recipient BrainId at index {i}.", nameof(recipients));
            }
            normalized[i] = id;
        }
        return normalized;
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is { } length && length > BrainBlobLimits.MaxBodyBytes)
        {
            throw new InvalidDataException($"Downloaded blob exceeds maximum allowed size of {BrainBlobLimits.MaxBodyBytes} bytes.");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) { break; }
            total += read;
            if (total > BrainBlobLimits.MaxBodyBytes)
            {
                throw new InvalidDataException($"Downloaded blob exceeds maximum allowed size of {BrainBlobLimits.MaxBodyBytes} bytes.");
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private void VerifyDigests(HttpResponseMessage response, string actualSha256, string? expectedSha256)
    {
        if (response.Headers.TryGetValues(options.ContentSha256HeaderName, out var headerValues))
        {
            var headerSha = headerValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(headerSha) && !string.Equals(headerSha, actualSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new CryptographicException("Downloaded blob SHA-256 does not match the relay Content-Sha256 header.");
            }
        }
        if (expectedSha256 is not null && !string.Equals(expectedSha256, actualSha256, StringComparison.Ordinal))
        {
            throw new CryptographicException("Downloaded blob SHA-256 does not match the expected digest.");
        }
    }
}
