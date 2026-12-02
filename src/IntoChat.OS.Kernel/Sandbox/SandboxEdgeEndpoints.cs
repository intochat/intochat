using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Microsoft.Windows;
using IntoChat.OS.Modules.Notifications;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.Sdk;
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
internal sealed class CodeBlockDelegate
{
    public const string Name = "flow.code-orchestration.block";
}

internal static class SandboxEdgeEndpoints
{
    internal sealed record EdgeSignalAck(bool Forwarded, string Signal);

    internal sealed record EdgeLogAck(bool Logged);

    internal sealed record EdgeStreamError(string Error);

    internal sealed record EdgeInvokeOutcome(int StatusCode, SandboxInvokeResponse Response);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/edge/sandbox").AllowAnonymous();

        group.MapPost("/invoke", async (
            HttpContext httpContext,
            SandboxInvokeRequest request,
            [FromServices] AppTokenService tokens,
            [FromServices] SdkAiAdapter ai,
            [FromServices] SdkTablesAdapter tables,
            [FromServices] IServiceProvider services,
            CancellationToken ct) =>
        {
            if (!TryAuthenticate(httpContext.Request, tokens, out var identity))
            {
                return Results.Unauthorized();
            }

            if (AcceptsNdjson(httpContext.Request))
            {
                var streamed = await TryStreamInvokeEdgeAsync(httpContext, identity, request, services, ct).ConfigureAwait(false);
                if (streamed is not null)
                {
                    return streamed;
                }
            }

            var outcome = await InvokeEdgeAsync(identity, request, ai, tables, services, ct).ConfigureAwait(false);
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
        SdkAiAdapter ai,
        SdkTablesAdapter tables,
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
                resultJson = await DispatchContractAsync(identity, request, ai, tables, services, ct).ConfigureAwait(false);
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
        SdkAiAdapter ai,
        SdkTablesAdapter tables,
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

        var args = argsDoc.RootElement;

        if (string.Equals(request.Contract, typeof(IBrainNotifications).FullName, StringComparison.Ordinal))
        {
            return await DispatchNotificationsAsync(identity.BrainId, request.Method, args, services, ct).ConfigureAwait(false);
        }

        if (string.Equals(request.Contract, typeof(IFolder).FullName, StringComparison.Ordinal))
        {
            var slot = string.IsNullOrWhiteSpace(request.Slot) ? "folder" : request.Slot;
            return await DispatchFolderAsync(identity.BrainId, slot, request.Method, args, services, ct).ConfigureAwait(false);
        }

        if (string.Equals(request.Contract, typeof(IAi).FullName, StringComparison.Ordinal))
        {
            return await DispatchAiAsync(identity.BrainId, request.Method, request.Slot, args, ai, ct).ConfigureAwait(false);
        }

        if (string.Equals(request.Contract, typeof(ITableHandle).FullName, StringComparison.Ordinal))
        {
            var tableName = !string.IsNullOrWhiteSpace(request.Slot)
                ? request.Slot
                : throw new ArgumentException("Table name slot is required for ITableHandle invocations.", nameof(request));
            return await DispatchTableAsync(identity.BrainId, identity.AppKey, tableName, request.Method, args, tables, ct).ConfigureAwait(false);
        }

        return await DispatchGenericSlotAsync(identity, request, args, services, ct).ConfigureAwait(false);
    }

    private static async Task<string?> DispatchNotificationsAsync(
        string brainId,
        string method,
        JsonElement args,
        IServiceProvider services,
        CancellationToken ct)
    {
        var inbox = SiloNeurons.Get<INotificationsInbox>(services, INotificationsInbox.Key(brainId));
        switch (method)
        {
            case nameof(IBrainNotifications.SendAsync):
                {
                    var req = ReadArg<NotificationRequest>(args, 0)
                        ?? throw new ArgumentException("NotificationRequest is required.");
                    var receipt = await inbox.SendAsync(req, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(receipt);
                }
            case nameof(IBrainNotifications.NotifyAsync):
                {
                    var title = ReadArg<string>(args, 0) ?? throw new ArgumentException("Notification title is required.");
                    var body = ReadArg<string>(args, 1) ?? string.Empty;
                    var priority = args.GetArrayLength() > 2 ? ReadArg<NotificationPriority>(args, 2) : NotificationPriority.Normal;
                    var receipt = await inbox.NotifyAsync(title, body, priority, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(receipt);
                }
            case nameof(IBrainNotifications.ListAsync):
                {
                    var limit = args.GetArrayLength() > 0 ? ReadArg<int>(args, 0) : 50;
                    var unreadOnly = args.GetArrayLength() > 1 && ReadArg<bool>(args, 1);
                    var items = await inbox.ListAsync(limit, unreadOnly, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(items);
                }
            case nameof(IBrainNotifications.MarkReadAsync):
                {
                    var notificationId = ReadArg<string>(args, 0) ?? throw new ArgumentException("NotificationId is required.");
                    await inbox.MarkReadAsync(notificationId, ct).WaitAsync(ct).ConfigureAwait(false);
                    return null;
                }
            case nameof(IBrainNotifications.MarkAllReadAsync):
                await inbox.MarkAllReadAsync(ct).WaitAsync(ct).ConfigureAwait(false);
                return null;
            default:
                throw new NotSupportedException($"Unsupported INotifications method '{method}'.");
        }
    }

    private static async Task<string?> DispatchFolderAsync(
        string brainId,
        string slot,
        string method,
        JsonElement args,
        IServiceProvider services,
        CancellationToken ct)
    {
        var gateway = SiloNeurons.Get<IWindowsFolderGateway>(services, IWindowsFolderGateway.Key(brainId));
        switch (method)
        {
            case nameof(IFolder.ListAsync):
                {
                    var relativePath = args.GetArrayLength() > 0 ? (ReadArg<string>(args, 0) ?? string.Empty) : string.Empty;
                    var entries = await gateway.ListAsync(slot, relativePath, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(entries);
                }
            case nameof(IFolder.ReadTextAsync):
                {
                    var relativePath = ReadArg<string>(args, 0) ?? throw new ArgumentException("Relative path is required.");
                    var content = await gateway.ReadTextAsync(slot, relativePath, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(content);
                }
            case nameof(IFolder.ReadBytesAsync):
                {
                    var relativePath = ReadArg<string>(args, 0) ?? throw new ArgumentException("Relative path is required.");
                    var bytes = await gateway.ReadBytesAsync(slot, relativePath, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(bytes);
                }
            case nameof(IFolder.WriteTextAsync):
                {
                    var relativePath = ReadArg<string>(args, 0) ?? throw new ArgumentException("Relative path is required.");
                    var content = ReadArg<string>(args, 1) ?? string.Empty;
                    await gateway.WriteTextAsync(slot, relativePath, content, ct).WaitAsync(ct).ConfigureAwait(false);
                    return null;
                }
            case nameof(IFolder.WriteBytesAsync):
                {
                    var relativePath = ReadArg<string>(args, 0) ?? throw new ArgumentException("Relative path is required.");
                    var content = ReadArg<byte[]>(args, 1) ?? [];
                    await gateway.WriteBytesAsync(slot, relativePath, content, ct).WaitAsync(ct).ConfigureAwait(false);
                    return null;
                }
            case nameof(IFolder.ExistsAsync):
                {
                    var relativePath = ReadArg<string>(args, 0) ?? throw new ArgumentException("Relative path is required.");
                    var exists = await gateway.ExistsAsync(slot, relativePath, ct).WaitAsync(ct).ConfigureAwait(false);
                    return Serialize(exists);
                }
            case nameof(IFolder.DeleteAsync):
                {
                    var relativePath = ReadArg<string>(args, 0) ?? throw new ArgumentException("Relative path is required.");
                    await gateway.DeleteAsync(slot, relativePath, ct).WaitAsync(ct).ConfigureAwait(false);
                    return null;
                }
            case nameof(IFolder.MoveAsync):
                {
                    var src = ReadArg<string>(args, 0) ?? throw new ArgumentException("Source path is required.");
                    var dst = ReadArg<string>(args, 1) ?? throw new ArgumentException("Destination path is required.");
                    await gateway.MoveAsync(slot, src, dst, ct).WaitAsync(ct).ConfigureAwait(false);
                    return null;
                }
            default:
                throw new NotSupportedException($"Unsupported IFolder method '{method}'.");
        }
    }

    private static async Task<string?> DispatchAiAsync(
        string brainId,
        string method,
        string? targetTypeHint,
        JsonElement args,
        SdkAiAdapter ai,
        CancellationToken ct)
    {
        switch (method)
        {
            case nameof(IAi.AskAsync):
                {
                    var prompt = ReadArg<string>(args, 0) ?? throw new ArgumentException("Prompt is required.");
                    var systemPrompt = args.GetArrayLength() > 1 ? ReadArg<string>(args, 1) : null;
                    var answer = await ai.AskAsync(brainId, prompt, systemPrompt, ct).ConfigureAwait(false);
                    return Serialize(answer);
                }
            case nameof(IAi.ExtractAsync):
                {
                    var prompt = ReadArg<string>(args, 0) ?? throw new ArgumentException("Prompt is required.");
                    return await ai.ExtractJsonAsync(brainId, prompt, targetTypeHint, ct).ConfigureAwait(false);
                }
            default:
                throw new NotSupportedException($"Unsupported IAi method '{method}'.");
        }
    }

    private static async Task<string?> DispatchTableAsync(
        string brainId,
        string appKey,
        string tableName,
        string method,
        JsonElement args,
        SdkTablesAdapter tables,
        CancellationToken ct)
    {
        switch (method)
        {
            case nameof(ITableHandle.EnsureAsync):
                {
                    var columns = ReadArg<TableColumnSpec[]>(args, 0) ?? [];
                    await tables.EnsureAsync(brainId, appKey, tableName, columns, ct).ConfigureAwait(false);
                    return null;
                }
            case nameof(ITableHandle.UpsertAsync):
                {
                    var key = ReadArg<string>(args, 0) ?? throw new ArgumentException("Row key is required.");
                    var json = ReadArg<string>(args, 1) ?? "{}";
                    await tables.UpsertAsync(brainId, appKey, tableName, key, json, ct).ConfigureAwait(false);
                    return null;
                }
            case nameof(ITableHandle.GetAsync):
                {
                    var key = ReadArg<string>(args, 0) ?? throw new ArgumentException("Row key is required.");
                    var json = await tables.GetAsync(brainId, appKey, tableName, key, ct).ConfigureAwait(false);
                    return json is null ? null : Serialize(json);
                }
            case nameof(ITableHandle.ListAsync):
                {
                    var offset = args.GetArrayLength() > 0 ? ReadArg<int>(args, 0) : 0;
                    var limit = args.GetArrayLength() > 1 ? ReadArg<int>(args, 1) : 100;
                    var rows = await tables.ListAsync(brainId, appKey, tableName, offset, limit, ct).ConfigureAwait(false);
                    return Serialize(rows);
                }
            case nameof(ITableHandle.DeleteAsync):
                {
                    var key = ReadArg<string>(args, 0) ?? throw new ArgumentException("Row key is required.");
                    var deleted = await tables.DeleteAsync(brainId, appKey, tableName, key, ct).ConfigureAwait(false);
                    return Serialize(deleted);
                }
            default:
                throw new NotSupportedException($"Unsupported ITableHandle method '{method}'.");
        }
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
            var elements = new List<JsonElement>();
            await foreach (var item in EnumerateAsyncEnumerable(rawResult, ct).ConfigureAwait(false))
            {
                elements.Add(RuntimeProtocol.SerializeToElement(item, item?.GetType() ?? typeof(object)));
            }

            return JsonSerializer.Serialize(elements.ToArray(), SandboxEdgeJsonContext.Default.JsonElementArray);
        }

        var value = await TaskBoxing.UnwrapAsync(rawResult, arranged.Method.ReturnType, ct).ConfigureAwait(false);
        return value is null ? null : JsonSerializer.Serialize(value, value.GetType(), RuntimeProtocol.OptionsFor(value.GetType()));
    }

    private static bool AcceptsNdjson(HttpRequest request)
        => request.Headers.Accept.Any(static value =>
            value is not null && value.Contains("application/x-ndjson", StringComparison.OrdinalIgnoreCase));

    private static async Task<IResult?> TryStreamInvokeEdgeAsync(
        HttpContext httpContext,
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        IServiceProvider services,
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

            await StreamNdjsonAsync(httpContext, rawStream, ct).ConfigureAwait(false);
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
        var owner = identityClient is not null
            ? await identityClient.OwnerOfBrain(identity.BrainId).ConfigureAwait(false)
            : null;
        var resolvedAccount = string.IsNullOrWhiteSpace(owner?.AccountId) ? identity.BrainId : owner.AccountId;
        var appPrincipal = DigitalBrain.Capabilities.AppPrincipal.Id(identity.AppKey);
        return edge.App(identity.AppKey, new DigitalBrain.Access.Actor.Person(appPrincipal, resolvedAccount), new BrainId(identity.BrainId));
    }

    private static Type? TryFindGenericContract(string contractName, IServiceProvider services)
    {
        if (string.IsNullOrWhiteSpace(contractName)
            || string.Equals(contractName, typeof(IBrainNotifications).FullName, StringComparison.Ordinal)
            || string.Equals(contractName, typeof(IFolder).FullName, StringComparison.Ordinal)
            || string.Equals(contractName, typeof(IAi).FullName, StringComparison.Ordinal)
            || string.Equals(contractName, typeof(ITableHandle).FullName, StringComparison.Ordinal))
        {
            return null;
        }

        var assemblies = services.GetService<IContractAssemblySource>();
        return LoadedContracts.TryFind(contractName, assemblies)
            ?? LoadedContracts.TryFindInterface(contractName, assemblies)
            ?? KernelInvocationSink.ContractOf(contractName);
    }

    private static bool IsAsyncEnumerableReturn(Type returnType)
    {
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
        {
            return true;
        }

        return returnType.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
    }

    private static async Task StreamNdjsonAsync(HttpContext httpContext, object rawStream, CancellationToken ct)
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

                var json = JsonSerializer.Serialize(item, item?.GetType() ?? typeof(object), RuntimeProtocol.OptionsFor(item?.GetType() ?? typeof(object)));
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
            IntoChat.OS.Host.Logging.OsConsoleLog.For(typeof(SandboxEdgeEndpoints))
                .LogSwallowed(error, "Sandbox NDJSON stream faulted after response headers were sent.");
            var errJson = JsonSerializer.Serialize(new EdgeStreamError(error.Message), SandboxEdgeJsonContext.Default.EdgeStreamError);
            await httpContext.Response.WriteAsync(errJson + "\n", ct).ConfigureAwait(false);
            await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
        }
    }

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

    private static string ResolveDefaultSlotKey(Type contract)
    {
        var field = contract.GetField("DefaultKey", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        if (field?.IsLiteral == true && field.GetRawConstantValue() is string literal && !string.IsNullOrWhiteSpace(literal))
        {
            return literal;
        }

        return "default";
    }

    private static T? ReadArg<T>(JsonElement args, int index)
    {
        if (index >= args.GetArrayLength())
        {
            return default;
        }

        return args[index].Deserialize<T>(JsonSerializerOptions.Web);
    }

    private static string Serialize<T>(T value)
        => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
}
