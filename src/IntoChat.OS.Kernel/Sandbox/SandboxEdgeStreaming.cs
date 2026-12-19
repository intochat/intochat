using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

internal static partial class SandboxEdgeEndpoints
{
    private static async Task<string> SerializeAsyncStreamResultAsync(object rawResult, Type returnType, CancellationToken ct)
    {
        var streamItemType = ResolveStreamItemType(returnType);
        var elements = new List<JsonElement>();
        await foreach (var item in EnumerateAsyncEnumerable(rawResult, ct).ConfigureAwait(false))
        {
            elements.Add(RuntimeProtocol.SerializeToElement(item, streamItemType ?? item?.GetType() ?? typeof(object)));
        }

        return JsonSerializer.Serialize(elements.ToArray(), SandboxEdgeJsonContext.Default.JsonElementArray);
    }

    private static bool AcceptsNdjson(HttpRequest request)
        => request.Headers.Accept.Any(static value =>
            value is not null && value.Contains("application/x-ndjson", StringComparison.OrdinalIgnoreCase));

    private static async Task<IResult?> TryStreamInvokeEdgeAsync(
        HttpContext httpContext,
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        IServiceProvider services,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            return await ExecuteStreamInvokeAsync(httpContext, identity, request, services, logger, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or ConfinementDenied)
        {
            return Results.Json(new SandboxInvokeResponse(null, error.Message), SandboxWireJsonContext.Default.SandboxInvokeResponse, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or KeyNotFoundException)
        {
            return Results.Json(new SandboxInvokeResponse(null, error.Message), SandboxWireJsonContext.Default.SandboxInvokeResponse, statusCode: StatusCodes.Status404NotFound);
        }
        catch (Exception error) when (error is ArgumentException or BindingException or JsonException or NotSupportedException)
        {
            return Results.Json(new SandboxInvokeResponse(null, error.Message), SandboxWireJsonContext.Default.SandboxInvokeResponse, statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }

    private static async Task<IResult?> ExecuteStreamInvokeAsync(
        HttpContext httpContext, VerifiedAppToken identity, SandboxInvokeRequest request,
        IServiceProvider services, ILogger logger, CancellationToken ct)
    {
        EnforceTokenScope(identity, request.Contract);
        if (!TryPrepareStreamCall(request, services, out var contract, out var arranged)
            || !IsAsyncEnumerableReturn(arranged.Method.ReturnType))
        {
            return null;
        }

        var caller = await CreateEdgeCallerAsync(identity, services).ConfigureAwait(false);
        var edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
        using var scope = edge is not null && caller is not null ? edge.Enter(caller) : null;
        var rawStream = InvokePreparedContract(identity, request, contract, arranged, services, ct);
        if (rawStream is null)
        {
            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            httpContext.Response.ContentType = "application/x-ndjson";
            return Results.Empty;
        }

        await StreamNdjsonAsync(httpContext, rawStream, ResolveStreamItemType(arranged.Method.ReturnType), logger, ct).ConfigureAwait(false);
        return Results.Empty;
    }

    private static bool TryPrepareStreamCall(
        SandboxInvokeRequest request, IServiceProvider services, out Type contract, out ArrangedCall arranged)
    {
        using var argsDoc = string.IsNullOrWhiteSpace(request.ArgsJson) ? JsonDocument.Parse("[]") : JsonDocument.Parse(request.ArgsJson);
        if (argsDoc.RootElement.ValueKind != JsonValueKind.Array || TryFindGenericContract(request.Contract, services) is not { } resolved)
        {
            contract = null!;
            arranged = default!;
            return false;
        }

        contract = resolved;
        arranged = NeuronBinder.Arrange(contract, request.Method, argsDoc.RootElement);
        return true;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract return types and async streams are preserved by AotPreservationGenerator.")]
    private static Type? ResolveStreamItemType(Type returnType)
    {
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
        {
            return returnType.GetGenericArguments()[0];
        }

        var iface = returnType.GetInterfaces()
            .FirstOrDefault(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
        return iface?.GetGenericArguments()[0];
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract return types and async streams are preserved by AotPreservationGenerator.")]
    private static bool IsAsyncEnumerableReturn(Type returnType)
        => (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
            || returnType.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));

    private static async Task StreamNdjsonAsync(HttpContext httpContext, object rawStream, Type? declaredItemType, ILogger logger, CancellationToken ct)
    {
        var headersSent = false;
        try
        {
            await foreach (var item in EnumerateAsyncEnumerable(rawStream, ct).ConfigureAwait(false))
            {
                if (!headersSent)
                {
                    httpContext.Response.StatusCode = StatusCodes.Status200OK;
                    httpContext.Response.ContentType = "application/x-ndjson";
                    headersSent = true;
                }

                await WriteNdjsonItemAsync(httpContext, item, declaredItemType, ct).ConfigureAwait(false);
            }

            if (!headersSent)
            {
                httpContext.Response.StatusCode = StatusCodes.Status200OK;
                httpContext.Response.ContentType = "application/x-ndjson";
            }
        }
        catch (Exception error) when (headersSent && error is not OperationCanceledException)
        {
            await WriteNdjsonErrorAsync(httpContext, error, logger, ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteNdjsonItemAsync(HttpContext httpContext, object? item, Type? declaredItemType, CancellationToken ct)
    {
        var serializeType = declaredItemType is not null && declaredItemType != typeof(object)
            ? declaredItemType
            : item?.GetType() ?? typeof(object);
        var json = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(item, serializeType));
        await httpContext.Response.WriteAsync(json + "\n", ct).ConfigureAwait(false);
        await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task WriteNdjsonErrorAsync(HttpContext httpContext, Exception error, ILogger logger, CancellationToken ct)
    {
        Warn_Sandbox_NDJSON_stream_faulted_after_(logger, error);
        var errJson = JsonSerializer.Serialize(new EdgeStreamError(error.Message), SandboxEdgeJsonContext.Default.EdgeStreamError);
        await httpContext.Response.WriteAsync(errJson + "\n", ct).ConfigureAwait(false);
        await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
    }

    private static IAsyncEnumerable<object?> EnumerateAsyncEnumerable(object rawStream, CancellationToken ct)
        => rawStream switch
        {
            IAsyncEnumerable<object?> refStream => BoxStream(refStream, ct),
            IAsyncEnumerable<int> intStream => BoxStream(intStream, ct),
            IAsyncEnumerable<long> longStream => BoxStream(longStream, ct),
            IAsyncEnumerable<bool> boolStream => BoxStream(boolStream, ct),
            IAsyncEnumerable<double> doubleStream => BoxStream(doubleStream, ct),
            IAsyncEnumerable<decimal> decimalStream => BoxStream(decimalStream, ct),
            IAsyncEnumerable<Guid> guidStream => BoxStream(guidStream, ct),
            IAsyncEnumerable<DateTimeOffset> dtoStream => BoxStream(dtoStream, ct),
            IAsyncEnumerable<DateTime> dtStream => BoxStream(dtStream, ct),
            IAsyncEnumerable<JsonElement> jsonStream => BoxStream(jsonStream, ct),
            _ => throw new NotSupportedException($"Stream type '{rawStream.GetType().FullName}' is not supported for AOT edge enumeration."),
        };

    private static async IAsyncEnumerable<object?> BoxStream<T>(
        IAsyncEnumerable<T> stream,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in stream.WithCancellation(ct).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sandbox NDJSON stream faulted after response headers were sent.")]
    private static partial void Warn_Sandbox_NDJSON_stream_faulted_after_(ILogger logger, Exception exception);
}
