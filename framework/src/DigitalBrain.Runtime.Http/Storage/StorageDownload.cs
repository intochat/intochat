using DigitalBrain.Capabilities.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace DigitalBrain.Runtime.Http.Storage;

public interface IStorageContentAuthorizer
{
    Task Authorise(BrainId brain, string storageKey, ItemId item, CancellationToken ct);
}

public sealed class Download
{
    public IResult? Error { get; init; }
    public Stream? Content { get; init; }
    public byte[]? Ranged { get; init; }
    public string ContentType { get; init; } = "application/octet-stream";
    public string FileName { get; init; } = "download";
    public bool Inline { get; init; }
    public bool Seekable { get; init; }
    public DateTimeOffset? Modified { get; init; }
    public string? ETag { get; init; }
    public long Start { get; init; }
    public long End { get; init; }
    public long? Total { get; init; }

    public static Download Fail(IResult error) => new() { Error = error };
}

internal static class StorageGatewayHelpers
{
    public static readonly HashSet<string> InlineTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/webp", "image/svg+xml", "image/bmp", "image/x-icon", "image/avif",
        "audio/mpeg", "audio/wav", "audio/ogg", "audio/aac", "audio/flac", "audio/mp4", "audio/x-m4a",
        "video/mp4", "video/webm", "video/ogg", "video/quicktime", "video/x-matroska",
        "text/plain", "application/pdf",
    };

    public readonly record struct Slice(long Start, long? Length);

    public static Slice? Range(HttpRequest request)
    {
        var header = request.Headers.Range.ToString();
        if (header.Length == 0 || !RangeHeaderValue.TryParse(header, out var parsed) || parsed.Ranges.Count != 1) { return null; }
        var part = parsed.Ranges.First();
        if (part.From is not { } start) { return null; }
        long? length = part.To is { } end ? end - start + 1 : null;
        return length is < 0 ? null : new Slice(start, length);
    }

    public static long Limit(Quota quota)
    {
        var cap = StorageContentGateway.MaxBytes;
        if (quota.State == QuotaState.Known && quota.Total is { } total) { cap = Math.Min(cap, total); }
        if (quota.State == QuotaState.Known && quota.Used is { } used && quota.Total is { } all)
        {
            cap = Math.Min(cap, Math.Max(0, all - used));
        }
        return cap;
    }

    public static IResult Map(StorageException error) => error switch
    {
        NotFound => Missing(),
        Denied => Location(),
        Unavailable => Results.Text("That storage is not on this machine.", statusCode: StatusCodes.Status503ServiceUnavailable),
        QuotaExceeded => TooLarge(),
        _ => Results.Text("That storage cannot do this.", statusCode: StatusCodes.Status400BadRequest),
    };

    public static IResult Missing() => Results.Text("That file is not here.", statusCode: StatusCodes.Status404NotFound);
    public static IResult Location() => Results.Text("That location is not available.", statusCode: StatusCodes.Status403Forbidden);
    public static IResult Refused() => Results.Text("Upload was refused.", statusCode: StatusCodes.Status403Forbidden);
    public static IResult TooLarge() => Results.Text("File is too large.", statusCode: StatusCodes.Status413PayloadTooLarge);
}
