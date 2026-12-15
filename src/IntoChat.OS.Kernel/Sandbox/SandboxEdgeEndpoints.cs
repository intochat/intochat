using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

/// <summary>
/// Kernel HTTP edge gateway handling capability RPCs, signals, and logs originating from
/// sandboxed apps running inside the hardened <c>IntoChat.OS.Sandbox</c> worker.
/// </summary>
// The approved code block's run, acting for the owner who approved its needs (owner decision (a), 30 Nov 2026): a declared delegate
// with the narrowest act list, none. No caller since IClientGrants was removed (OS-63); orch- runs act as themselves under Identity grants.
[DigitalBrain.Access.OwnerDelegate(Name, Acts = [])]
internal sealed partial class CodeBlockDelegate
{
    public const string Name = "flow.code-orchestration.block";
}

internal static partial class SandboxEdgeEndpoints
{
    internal sealed partial record EdgeSignalAck(bool Forwarded, string Signal);

    internal sealed partial record EdgeLogAck(bool Logged);

    internal sealed partial record EdgeStreamError(string Error);

    internal sealed partial record EdgeInvokeOutcome(int StatusCode, SandboxInvokeResponse Response);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/edge/sandbox").AllowAnonymous();

        group.MapPost("/invoke", async (
            HttpContext httpContext,
            SandboxInvokeRequest request,
            [FromServices] AppTokenService tokens,
            [FromServices] IServiceProvider services,
            [FromServices] ILoggerFactory loggers,
            CancellationToken ct) =>
        {
            if (!TryAuthenticate(httpContext.Request, tokens, out var identity))
            {
                return Results.Unauthorized();
            }

            if (AcceptsNdjson(httpContext.Request))
            {
                var logger = loggers.CreateLogger("IntoChat.OS.Sandbox.Invoke");
                var streamed = await TryStreamInvokeEdgeAsync(httpContext, identity, request, services, logger, ct).ConfigureAwait(false);
                if (streamed is not null)
                {
                    return streamed;
                }
            }

            var outcome = await InvokeEdgeAsync(identity, request, services, ct).ConfigureAwait(false);
            return Results.Json(outcome.Response, SandboxWireJsonContext.Default.SandboxInvokeResponse, statusCode: outcome.StatusCode);
        });

        group.MapPost("/signals", async (
            HttpRequest httpRequest,
            SandboxSignalRequest request,
            [FromServices] AppTokenService tokens,
            [FromServices] ISandboxRuntimeBridge bridge,
            [FromServices] IServiceProvider services,
            [FromServices] ILoggerFactory loggers,
            CancellationToken ct) =>
        {
            if (!TryAuthenticate(httpRequest, tokens, out var identity))
            {
                return Results.Unauthorized();
            }

            if (services.GetService<IBrainJournalWriter>() is { } journalWriter)
            {
                try
                {
                    var brainId = identity.BrainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(identity.BrainId);
                    var publisher = new NeuronId(brainId, "app", identity.AppKey).ToString();
                    var jsonBytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(request.PayloadJson) ? "{}" : request.PayloadJson);
                    await journalWriter.Append(
                        identity.BrainId,
                        state: null,
                        publisher,
                        [new JournalSignalWrite(request.SignalName, jsonBytes)],
                        ct).ConfigureAwait(false);
                }
                catch (JournalPayloadException error)
                {
                    loggers.CreateLogger("IntoChat.OS.Sandbox.Signals").LogDebug(
                        error,
                        "Sandbox signal '{Signal}' on '{BrainId}/{AppKey}' bypassed BrainJournalWriter as ad-hoc payload.",
                        request.SignalName,
                        identity.BrainId,
                        identity.AppKey);
                }
            }

            await bridge.ForwardSignalAsync(identity.BrainId, request.SignalName, request.PayloadJson, ct).ConfigureAwait(false);
            return Results.Json(new EdgeSignalAck(true, request.SignalName), SandboxEdgeJsonContext.Default.EdgeSignalAck);
        });

        group.MapPost("/logs", (
            HttpRequest httpRequest,
            SandboxLogRequest request,
            [FromServices] AppTokenService tokens,
            [FromServices] ILoggerFactory loggers) =>
        {
            if (!TryAuthenticate(httpRequest, tokens, out var identity))
            {
                return Results.Unauthorized();
            }

            var logger = loggers.CreateLogger("IntoChat.OS.Sandbox.AppLog");
            logger.LogInformation(
                "[{BrainId}/{AppKey}] ({TimestampUtc}) {Message}",
                identity.BrainId,
                identity.AppKey,
                request.TimestampUtc,
                request.Message);
            return Results.Json(new EdgeLogAck(true), SandboxEdgeJsonContext.Default.EdgeLogAck);
        });
    }

    internal static bool TryAuthenticateToken(
        string? token,
        string? claimedBrain,
        string? claimedApp,
        AppTokenService tokens,
        out VerifiedAppToken identity)
    {
        identity = null!;
        if (!tokens.TryVerify(token, out var verified) || verified is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(claimedBrain)
            && !string.Equals(claimedBrain, verified.BrainId, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(claimedApp)
            && !string.Equals(claimedApp, verified.AppKey, StringComparison.Ordinal))
        {
            return false;
        }

        identity = verified;
        return true;
    }

    internal static async Task<EdgeInvokeOutcome> InvokeEdgeAsync(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        IServiceProvider services,
        CancellationToken ct)
    {
        try
        {
            EnforceTokenScope(identity, request.Contract);

            string? resultJson;
            var edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
            var caller = await CreateEdgeCallerAsync(identity, services).ConfigureAwait(false);
            using (edge is not null && caller is not null ? edge.Enter(caller) : null)
            {
                resultJson = await DispatchContractAsync(identity, request, services, ct).ConfigureAwait(false);
            }

            return new EdgeInvokeOutcome(StatusCodes.Status200OK, new SandboxInvokeResponse(resultJson));
        }
        catch (Exception error) when (error is UnauthorizedAccessException or DigitalBrain.Capabilities.Storage.Confinement.ConfinementDenied)
        {
            return new EdgeInvokeOutcome(StatusCodes.Status403Forbidden, new SandboxInvokeResponse(null, error.Message));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or KeyNotFoundException)
        {
            return new EdgeInvokeOutcome(StatusCodes.Status404NotFound, new SandboxInvokeResponse(null, error.Message));
        }
        catch (Exception error) when (error is ArgumentException or BindingException or JsonException or NotSupportedException)
        {
            return new EdgeInvokeOutcome(StatusCodes.Status422UnprocessableEntity, new SandboxInvokeResponse(null, error.Message));
        }
    }

    internal static void EnforceTokenScope(VerifiedAppToken identity, string requestedContract)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (!identity.IsScoped)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(requestedContract))
        {
            throw new UnauthorizedAccessException("Scoped AppToken rejected empty contract invocation.");
        }

        var resolvedType = KernelInvocationSink.ContractOf(requestedContract);
        if (IntoChat.OS.Host.Surface.NeuronContractDiscovery.IsAuthorityContract(requestedContract)
            || (resolvedType is not null && IntoChat.OS.Host.Surface.NeuronContractDiscovery.IsAuthorityOrInternal(resolvedType)))
        {
            throw new UnauthorizedAccessException(
                $"Contract '{requestedContract}' is restricted and cannot be invoked with a scoped AppToken.");
        }

        var allowed = identity.AllowedContracts ?? [];
        if (!IntoChat.OS.Host.Surface.NeuronContractDiscovery.IsContractAllowed(requestedContract, resolvedType, allowed))
        {
            var granted = allowed.Length == 0 ? "<none>" : string.Join(", ", allowed);
            throw new UnauthorizedAccessException(
                $"Contract '{requestedContract}' is outside the scoped AppToken's granted contracts [{granted}].");
        }
    }

    private static bool TryAuthenticate(
        HttpRequest request,
        AppTokenService tokens,
        out VerifiedAppToken identity)
        => TryAuthenticateToken(
            request.Headers["X-App-Token"].FirstOrDefault(),
            request.Headers["X-Brain-Id"].FirstOrDefault(),
            request.Headers["X-App-Key"].FirstOrDefault(),
            tokens,
            out identity);

    private static async Task<string?> DispatchContractAsync(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        IServiceProvider services,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Method);

        using var argsDoc = string.IsNullOrWhiteSpace(request.ArgsJson)
            ? JsonDocument.Parse("[]")
            : JsonDocument.Parse(request.ArgsJson);
        if (argsDoc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException("Sandbox argsJson must be a JSON array.", nameof(request));
        }

        return await DispatchGenericSlotAsync(identity, request, argsDoc.RootElement, services, ct).ConfigureAwait(false);
    }

    private static async Task<string?> DispatchGenericSlotAsync(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        JsonElement args,
        IServiceProvider services,
        CancellationToken ct)
    {
        var assemblies = services.GetService<IContractAssemblySource>();
        var contract = LoadedContracts.TryFind(request.Contract, assemblies)
            ?? LoadedContracts.TryFindInterface(request.Contract, assemblies)
            ?? KernelInvocationSink.ContractOf(request.Contract)
            ?? throw new NotSupportedException($"Contract '{request.Contract}' is not registered in the kernel.");
        var neuronType = LoadedContracts.ResolveNeuronType(contract)
            ?? throw new NotSupportedException($"Contract '{request.Contract}' does not declare [DefaultNeuronType], a hosted [Neuron], or [NeuronAlias].");

        var slotKey = string.IsNullOrWhiteSpace(request.Slot) ? ResolveDefaultSlotKey(contract) : request.Slot.Trim();
        var neuronId = new NeuronId(new BrainId(identity.BrainId), neuronType, slotKey);
        var proxy = SiloNeurons.Get(services, contract, neuronId);

        var arranged = NeuronBinder.Arrange(contract, request.Method, args);
        var invokeArgs = NeuronBinder.DeserializeArguments(arranged, ct);

        object? rawResult;
        try
        {
            rawResult = arranged.Method.Invoke(proxy, invokeArgs);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }

        if (IsAsyncEnumerableReturn(arranged.Method.ReturnType) && rawResult is not null)
        {
            var streamItemType = ResolveStreamItemType(arranged.Method.ReturnType);
            var elements = new List<JsonElement>();
            await foreach (var item in EnumerateAsyncEnumerable(rawResult, ct).ConfigureAwait(false))
            {
                elements.Add(RuntimeProtocol.SerializeToElement(item, streamItemType ?? item?.GetType() ?? typeof(object)));
            }

            return JsonSerializer.Serialize(elements.ToArray(), SandboxEdgeJsonContext.Default.JsonElementArray);
        }

        var value = await TaskBoxing.UnwrapAsync(rawResult, arranged.Method.ReturnType, ct).ConfigureAwait(false);
        if (value is null)
        {
            return null;
        }

        var declaredReturnType = ResolveDeclaredReturnType(arranged.Method.ReturnType, value);
        return System.Text.Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(value, declaredReturnType));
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
            EnforceTokenScope(identity, request.Contract);

            using var argsDoc = string.IsNullOrWhiteSpace(request.ArgsJson)
                ? JsonDocument.Parse("[]")
                : JsonDocument.Parse(request.ArgsJson);
            if (argsDoc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var contract = TryFindGenericContract(request.Contract, services);
            if (contract is null)
            {
                return null;
            }

            var arranged = NeuronBinder.Arrange(contract, request.Method, argsDoc.RootElement);
            if (!IsAsyncEnumerableReturn(arranged.Method.ReturnType))
            {
                return null;
            }

            var caller = await CreateEdgeCallerAsync(identity, services).ConfigureAwait(false);
            var edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
            using var scope = edge is not null && caller is not null ? edge.Enter(caller) : null;

            var neuronType = LoadedContracts.ResolveNeuronType(contract)
                ?? throw new NotSupportedException($"Contract '{request.Contract}' does not declare [DefaultNeuronType], a hosted [Neuron], or [NeuronAlias].");
            var slotKey = string.IsNullOrWhiteSpace(request.Slot) ? ResolveDefaultSlotKey(contract) : request.Slot.Trim();
            var neuronId = new NeuronId(new BrainId(identity.BrainId), neuronType, slotKey);
            var proxy = SiloNeurons.Get(services, contract, neuronId);
            var invokeArgs = NeuronBinder.DeserializeArguments(arranged, ct);

            object? rawStream;
            try
            {
                rawStream = arranged.Method.Invoke(proxy, invokeArgs);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                ExceptionDispatchInfo.Capture(inner).Throw();
                throw;
            }

            if (rawStream is null)
            {
                httpContext.Response.StatusCode = StatusCodes.Status200OK;
                httpContext.Response.ContentType = "application/x-ndjson";
                return Results.Empty;
            }

            await StreamNdjsonAsync(httpContext, rawStream, ResolveStreamItemType(arranged.Method.ReturnType), logger, ct).ConfigureAwait(false);
            return Results.Empty;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or DigitalBrain.Capabilities.Storage.Confinement.ConfinementDenied)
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

    private static async Task<DigitalBrain.Access.Caller?> CreateEdgeCallerAsync(VerifiedAppToken identity, IServiceProvider services)
    {
        var edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
        if (edge is null)
        {
            return null;
        }

        var identityClient = services.GetService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>();
        var stamp = await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners
            .ResolveOrFallbackStampAsync(identityClient, new BrainId(identity.BrainId))
            .ConfigureAwait(false);
        return stamp.ToAppCaller(edge, identity.AppKey);
    }

    private static Type? TryFindGenericContract(string contractName, IServiceProvider services)
    {
        if (string.IsNullOrWhiteSpace(contractName))
        {
            return null;
        }

        var assemblies = services.GetService<IContractAssemblySource>();
        return LoadedContracts.TryFind(contractName, assemblies)
            ?? LoadedContracts.TryFindInterface(contractName, assemblies)
            ?? KernelInvocationSink.ContractOf(contractName);
    }

    private static Type ResolveDeclaredReturnType(Type returnType, object value)
    {
        if (returnType.IsGenericType)
        {
            var def = returnType.GetGenericTypeDefinition();
            if (def == typeof(Task<>) || def == typeof(ValueTask<>))
            {
                var unwrapped = returnType.GetGenericArguments()[0];
                return unwrapped == typeof(object) ? value.GetType() : unwrapped;
            }
        }

        return returnType == typeof(object) ? value.GetType() : returnType;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract return types and async streams are preserved by AotPreservationGenerator.")]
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

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract return types and async streams are preserved by AotPreservationGenerator.")]
    private static bool IsAsyncEnumerableReturn(Type returnType)
    {
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
        {
            return true;
        }

        return returnType.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
    }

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

                var serializeType = declaredItemType is not null && declaredItemType != typeof(object)
                    ? declaredItemType
                    : item?.GetType() ?? typeof(object);
                var json = System.Text.Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(item, serializeType));
                await httpContext.Response.WriteAsync(json + "\n", ct).ConfigureAwait(false);
                await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }

            if (!headersSent)
            {
                httpContext.Response.StatusCode = StatusCodes.Status200OK;
                httpContext.Response.ContentType = "application/x-ndjson";
            }
        }
        catch (Exception error) when (headersSent && error is not OperationCanceledException)
        {
            Warn_Sandbox_NDJSON_stream_faulted_after_(logger, error);
            var errJson = JsonSerializer.Serialize(new EdgeStreamError(error.Message), SandboxEdgeJsonContext.Default.EdgeStreamError);
            await httpContext.Response.WriteAsync(errJson + "\n", ct).ConfigureAwait(false);
            await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "IAsyncEnumerable<T> and IAsyncEnumerator<T> members are preserved on compiled neuron stream return types.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "IAsyncEnumerable<T> and IAsyncEnumerator<T> members are preserved on compiled neuron stream return types.")]
    private static async IAsyncEnumerable<object?> EnumerateAsyncEnumerable(
        object rawStream,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var getEnumerator = rawStream.GetType().GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])
            ?? rawStream.GetType().GetInterfaces()
                .FirstOrDefault(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
                ?.GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])
            ?? throw new NotSupportedException($"Stream type '{rawStream.GetType().FullName}' does not expose GetAsyncEnumerator.");

        var enumerator = getEnumerator.Invoke(rawStream, [ct])!;
        var enumType = enumerator.GetType();
        var moveNextMethod = enumType.GetMethod("MoveNextAsync", Type.EmptyTypes)
            ?? enumType.GetInterfaces().Select(static i => i.GetMethod("MoveNextAsync", Type.EmptyTypes)).FirstOrDefault(static m => m is not null)!;
        var currentProp = enumType.GetProperty("Current")
            ?? enumType.GetInterfaces().Select(static i => i.GetProperty("Current")).FirstOrDefault(static p => p is not null)!;

        try
        {
            while (await ((ValueTask<bool>)moveNextMethod.Invoke(enumerator, null)!).ConfigureAwait(false))
            {
                yield return currentProp.GetValue(enumerator);
            }
        }
        finally
        {
            if (enumerator is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract public constants (DefaultKey) are preserved by AotPreservationGenerator.")]
    private static string ResolveDefaultSlotKey(Type contract)
    {
        var field = contract.GetField("DefaultKey", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        if (field?.IsLiteral == true && field.GetRawConstantValue() is string literal && !string.IsNullOrWhiteSpace(literal))
        {
            return literal;
        }

        return "default";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sandbox NDJSON stream faulted after response headers were sent.")]
    private static partial void Warn_Sandbox_NDJSON_stream_faulted_after_(ILogger logger, Exception exception);
}
