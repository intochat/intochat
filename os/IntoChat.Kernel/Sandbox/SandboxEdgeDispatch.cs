using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Host.Orleans;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Wire;

namespace IntoChat.Kernel.Sandbox;

internal static partial class SandboxEdgeEndpoints
{
    internal static async Task<EdgeInvokeOutcome> InvokeEdgeAsync(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        IServiceProvider services,
        CancellationToken ct)
    {
        try
        {
            EnforceTokenScope(identity, request.Contract);
            var edge = services.GetService<IntoChat.Sdk.Identity.Access.CallerAuthority>();
            var caller = await CreateEdgeCallerAsync(identity, services).ConfigureAwait(false);
            using var scope = edge is not null && caller is not null ? edge.Enter(caller) : null;
            var resultJson = await DispatchContractAsync(identity, request, services, ct).ConfigureAwait(false);
            return new EdgeInvokeOutcome(StatusCodes.Status200OK, new SandboxInvokeResponse(resultJson));
        }
        catch (Exception error) when (error is UnauthorizedAccessException or ConfinementDenied)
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

    private static async Task<string?> DispatchContractAsync(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        IServiceProvider services,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Method);

        using var argsDoc = ParseArgsArray(request.ArgsJson);
        return await DispatchGenericSlotAsync(identity, request, argsDoc.RootElement, services, ct).ConfigureAwait(false);
    }

    private static JsonDocument ParseArgsArray(string? argsJson)
    {
        var doc = string.IsNullOrWhiteSpace(argsJson) ? JsonDocument.Parse("[]") : JsonDocument.Parse(argsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            doc.Dispose();
            throw new ArgumentException("Sandbox argsJson must be a JSON array.", nameof(argsJson));
        }

        return doc;
    }

    private static async Task<string?> DispatchGenericSlotAsync(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        JsonElement args,
        IServiceProvider services,
        CancellationToken ct)
    {
        var contract = TryFindGenericContract(request.Contract, services)
            ?? throw new NotSupportedException($"Contract '{request.Contract}' is not registered in the kernel.");
        var arranged = NeuronBinder.Arrange(contract, request.Method, args);
        var rawResult = InvokePreparedContract(identity, request, contract, arranged, services, ct);

        if (IsAsyncEnumerableReturn(arranged.Method.ReturnType) && rawResult is not null)
        {
            return await SerializeAsyncStreamResultAsync(rawResult, arranged.Method.ReturnType, ct).ConfigureAwait(false);
        }

        var value = await TaskBoxing.UnwrapAsync(rawResult, arranged.Method.ReturnType, ct).ConfigureAwait(false);
        if (value is null)
        {
            return null;
        }

        var declaredReturnType = ResolveDeclaredReturnType(arranged.Method.ReturnType, value);
        return Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(value, declaredReturnType));
    }

    private static object? InvokePreparedContract(
        VerifiedAppToken identity,
        SandboxInvokeRequest request,
        Type contract,
        ArrangedCall arranged,
        IServiceProvider services,
        CancellationToken ct)
    {
        var neuronType = LoadedContracts.ResolveNeuronType(contract)
            ?? throw new NotSupportedException($"Contract '{request.Contract}' does not declare [DefaultNeuronType], a hosted [Neuron], or [NeuronAlias].");
        var slotKey = string.IsNullOrWhiteSpace(request.Slot) ? ResolveDefaultSlotKey(contract) : request.Slot.Trim();
        var proxy = SiloNeurons.Get(services, contract, new NeuronId(new BrainId(identity.BrainId), neuronType, slotKey));
        var invokeArgs = NeuronBinder.DeserializeArguments(arranged, ct);

        try
        {
            return arranged.Method.Invoke(proxy, invokeArgs);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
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
            ?? ContractGrainBridge.FindContractType(contractName);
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

    private static string ResolveDefaultSlotKey(Type contract)
    {
        if (!IntoChat.Contracts.AssemblyTypeRegistry.TryGetPreserved(contract, out var preserved)) { return "default"; }
        var field = preserved.Type.GetField("DefaultKey", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        return field?.IsLiteral == true && field.GetRawConstantValue() is string literal && !string.IsNullOrWhiteSpace(literal)
            ? literal
            : "default";
    }
}
