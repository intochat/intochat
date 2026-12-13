using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Invocation;
using DigitalBrain.Modules.Validation;
using Microsoft.AspNetCore.Http;

namespace DigitalBrain.Runtime.Http.Surface;

// Uniform error bodies ({ code, ... }) and a bounded JSON body reader. Error bodies never echo input.
public static class HttpProblems
{
    public const int MaxBodyBytes = 4096;
    public const string RequestInvalid = "REQUEST_INVALID";
    public const string RateLimitedCode = "RATE_LIMITED";

    public static IResult Code(int status, string code) =>
        Results.Json(new CodeBody(code), ProblemJson.Default.CodeBody, statusCode: status);

    public static IResult BadRequest(string code) => Code(StatusCodes.Status400BadRequest, code);

    public static IResult RateLimited(DateTimeOffset? retryAt) =>
        Results.Json(new RateLimitedBody(RateLimitedCode, retryAt), ProblemJson.Default.RateLimitedBody,
            statusCode: StatusCodes.Status429TooManyRequests);

    public static IResult Validation(ValidationIssue[] issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        return Results.Json(new ValidationBody(RequestInvalid, issues), ProblemJson.Default.ValidationBody,
            statusCode: StatusCodes.Status400BadRequest);
    }

    public static Task<(T? Body, IResult? Failure)> ReadAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties)] T>(HttpRequest request, int maxBodyBytes = MaxBodyBytes) where T : class
        => ReadCoreAsync<T>(request, typeInfo: null, maxBodyBytes, CancellationToken.None);

    public static Task<(T? Body, IResult? Failure)> ReadAsync<T>(HttpRequest request, JsonTypeInfo<T> typeInfo, int maxBodyBytes = MaxBodyBytes) where T : class
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        return ReadCoreAsync(request, typeInfo, maxBodyBytes, CancellationToken.None);
    }

    public static async Task<(T? Body, IResult? Failure)> ReadValidatedAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties)] T>(HttpRequest request,
        IModuleValidator<T> validator, int maxBodyBytes = MaxBodyBytes, CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(validator);
        var (body, failure) = await ReadCoreAsync<T>(request, typeInfo: null, maxBodyBytes, cancellationToken).ConfigureAwait(false);
        if (failure is not null) { return (null, failure); }
        cancellationToken.ThrowIfCancellationRequested();
        request.HttpContext.RequestAborted.ThrowIfCancellationRequested();
        var issues = ModuleValidation.Validate(body!, validator);
        return issues.Length == 0 ? (body, null) : (null, Validation(issues));
    }

    public static async Task<(T? Body, IResult? Failure)> ReadValidatedAsync<T>(HttpRequest request,
        IModuleValidator<T> validator, JsonTypeInfo<T> typeInfo, int maxBodyBytes = MaxBodyBytes, CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(typeInfo);
        var (body, failure) = await ReadCoreAsync(request, typeInfo, maxBodyBytes, cancellationToken).ConfigureAwait(false);
        if (failure is not null) { return (null, failure); }
        cancellationToken.ThrowIfCancellationRequested();
        request.HttpContext.RequestAborted.ThrowIfCancellationRequested();
        var issues = ModuleValidation.Validate(body!, validator);
        return issues.Length == 0 ? (body, null) : (null, Validation(issues));
    }

    private static async Task<(T? Body, IResult? Failure)> ReadCoreAsync<T>(HttpRequest request,
        JsonTypeInfo<T>? typeInfo, int maxBodyBytes, CancellationToken cancellationToken) where T : class
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(maxBodyBytes, Array.MaxLength);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, request.HttpContext.RequestAborted);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        if (!request.HasJsonContentType())
        {
            return (null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        }

        var buffer = new byte[maxBodyBytes + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await request.Body.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (length > maxBodyBytes)
        {
            return (null, Code(StatusCodes.Status413PayloadTooLarge, RequestInvalid));
        }

        token.ThrowIfCancellationRequested();
        try
        {
            var decoded = typeInfo is not null
                ? JsonSerializer.Deserialize(buffer.AsSpan(0, length), typeInfo)
                : (T?)RuntimeProtocol.Deserialize(buffer.AsSpan(0, length), typeof(T));
            return decoded is { } body ? (body, null) : (null, BadRequest(RequestInvalid));
        }
        catch (JsonException)
        {
            return (null, BadRequest(RequestInvalid));
        }
    }
}

internal sealed record CodeBody(string Code);

internal sealed record RateLimitedBody(string Code, DateTimeOffset? RetryAt);

internal sealed record ValidationBody(string Code, ValidationIssue[] Issues);

internal sealed record RevisionConflictBody(string Error, long CurrentRevision);

internal sealed record ErrorBody(string Error);

// Web defaults = camelCase with nulls written, the same output the anonymous types gave.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CodeBody))]
[JsonSerializable(typeof(RateLimitedBody))]
[JsonSerializable(typeof(ValidationBody))]
[JsonSerializable(typeof(RevisionConflictBody))]
[JsonSerializable(typeof(ErrorBody))]
[JsonSerializable(typeof(NeuronsService.NeuronCallRequest))]
[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(DigitalBrain.Runtime.Http.Storage.UploadTicket))]
[JsonSerializable(typeof(JournalTailEndpoints.TailBatch))]
[JsonSerializable(typeof(JournalTailEndpoints.TailedSignal))]
internal sealed partial class ProblemJson : JsonSerializerContext;
