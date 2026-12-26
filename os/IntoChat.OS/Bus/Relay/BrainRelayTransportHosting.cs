using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Link;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Runtime.Relay;

public static class BrainRelayTransportHosting
{
    public const string HttpClientName = "IntoChatOS.BrainRelay";
    public const string CircleBlobRecipientsHeader = "X-IntoChat-Recipients";
    public const string CircleBlobContentSha256Header = "X-IntoChat-Content-Sha256";

    public static IServiceCollection AddKernelBrainRelayTransport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.AddOptions<BrainRelayOptions>()
            .Configure<IServiceProvider>(static (opts, sp) => sp.GetService<IConfiguration>()?.GetSection(BrainRelayOptions.SectionName).Bind(opts));
        _ = services.AddHttpClient(HttpClientName, static client => client.Timeout = TimeSpan.FromSeconds(60));
        services.TryAddSingleton(TimeProvider.System);
        RegisterRelayServices(services);
        return services;
    }

    private static void RegisterRelayServices(IServiceCollection services)
    {
        services.TryAddSingleton(static sp =>
        {
            var opts = sp.GetRequiredService<IOptionsMonitor<BrainRelayOptions>>().CurrentValue;
            var skew = opts.MaxClockSkew > TimeSpan.Zero ? opts.MaxClockSkew : BrainEnvelopeSealer.DefaultMaxClockSkew;
            var capacity = opts.ReplayCacheCapacity > 0 ? opts.ReplayCacheCapacity : BrainEnvelopeReplayCache.DefaultCapacity;
            return new BrainEnvelopeReplayCache(capacity, skew + skew);
        });
        services.TryAddSingleton(static sp => new BrainRelayKeyDirectory(sp, sp.GetService<ICallerAmbient>(), sp.GetService<IOptionsMonitor<BrainRelayOptions>>()));
        services.TryAddSingleton<IBrainKeyDirectory>(static sp => sp.GetRequiredService<BrainRelayKeyDirectory>());
        services.TryAddSingleton(static sp => new BrainRelayClientProvider(
            sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IOptionsMonitor<BrainRelayOptions>>(),
            sp.GetService<TimeProvider>(), sp.GetService<IServiceAssertionSigner>(), sp.GetService<ICallerAmbient>(),
            sp.GetService<IDeviceLinkCredentialsProvider>(), sp.GetService<ILogger<BrainRelayClientProvider>>()));
        services.TryAddSingleton<IBrainRelayClientProvider>(static sp => sp.GetRequiredService<BrainRelayClientProvider>());
        services.TryAddSingleton(BuildSealedTransport);
        services.TryAddSingleton<IBrainTransport>(static sp => sp.GetRequiredService<SealedRelayBrainTransport>());
        services.TryAddSingleton(BuildEnvelopeReceiver);
        services.TryAddSingleton<IBrainEnvelopeReceiver>(static sp => sp.GetRequiredService<BrainEnvelopeReceiver>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, BrainRelayPollService>());
    }

    private static SealedRelayBrainTransport BuildSealedTransport(IServiceProvider sp)
    {
        var opts = sp.GetRequiredService<IOptionsMonitor<BrainRelayOptions>>().CurrentValue;
        var callers = sp.GetRequiredService<ICallerAmbient>();
        var relayProvider = sp.GetRequiredService<BrainRelayClientProvider>();
        var directMesh = sp.GetService<IDirectBrainEnvelopeTransport>();
        var skew = opts.MaxClockSkew > TimeSpan.Zero ? opts.MaxClockSkew : BrainEnvelopeSealer.DefaultMaxClockSkew;
        BrainId? localBrain = !string.IsNullOrWhiteSpace(opts.LocalBrainId) ? new BrainId(opts.LocalBrainId) : null;

        return new SealedRelayBrainTransport(
            sp.GetRequiredService<IBrainKeySigner>(),
            callers,
            new KernelBrainRelayEndpoint(sp.GetRequiredService<IBrainKeyDirectory>(), directMesh, relayProvider, localBrain, callers),
            localBrain,
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            skew,
            sp.GetRequiredService<BrainEnvelopeReplayCache>());
    }

    private static async ValueTask<BrainEnvelope> DeliverAsync(
        IDirectBrainEnvelopeTransport? directMesh,
        BrainRelayClientProvider relayProvider,
        BrainEnvelope envelope,
        bool waitForReply,
        CancellationToken ct)
    {
        if (directMesh is not null && directMesh.HasDirectMeshRoute(envelope.To)
            && await directMesh.TryDeliverDirectAsync(envelope, ct).ConfigureAwait(false) is { } directReply)
        {
            return directReply;
        }

        var client = relayProvider.TryGetClient()
            ?? throw new InvalidOperationException("Cannot send remote brain envelope: neither a direct :7443 Sovereign Mesh peer route nor IntoChatOS:BrainRelay:RelayBaseUri is configured.");

        if (waitForReply)
        {
            return await client.SendAndWaitReplyAsync(envelope, ct).ConfigureAwait(false);
        }

        await client.SendOneWayAsync(envelope, ct).ConfigureAwait(false);
        return envelope;
    }

    private static bool IsRemoteBrain(
        BrainId brain, IDirectBrainEnvelopeTransport? directMesh, BrainRelayClientProvider relayProvider, BrainId? localBrain, ICallerAmbient callers)
    {
        if (brain.IsSystem) { return false; }
        if (!relayProvider.IsConfigured && !(directMesh?.HasDirectMeshRoute(brain) ?? false)) { return false; }
        if (localBrain is { } configuredLocal) { return brain != configuredLocal; }
        return callers.Current?.Brain is { IsSystem: false } active && brain != active;
    }

    private static BrainEnvelopeReceiver BuildEnvelopeReceiver(IServiceProvider sp)
    {
        var opts = sp.GetRequiredService<IOptionsMonitor<BrainRelayOptions>>().CurrentValue;
        var directory = sp.GetRequiredService<IBrainKeyDirectory>();
        var relayDirectory = sp.GetService<BrainRelayKeyDirectory>();
        var skew = opts.MaxClockSkew > TimeSpan.Zero ? opts.MaxClockSkew : BrainEnvelopeSealer.DefaultMaxClockSkew;
        BrainId? localBrain = !string.IsNullOrWhiteSpace(opts.LocalBrainId) ? new BrainId(opts.LocalBrainId) : null;

        return new BrainEnvelopeReceiver(
            sp.GetRequiredService<IBrainKeySigner>(),
            new KernelBrainEnvelopeTrustVerifier(localBrain, directory, relayDirectory),
            sp.GetRequiredService<CallerAuthority>(),
            new KernelBrainEnvelopeDispatcher(sp),
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            skew,
            sp.GetRequiredService<BrainEnvelopeReplayCache>());
    }

    private sealed class KernelBrainRelayEndpoint(
        IBrainKeyDirectory keyDirectory,
        IDirectBrainEnvelopeTransport? directMesh,
        BrainRelayClientProvider relayProvider,
        BrainId? localBrain,
        ICallerAmbient callers) : IBrainRelayEndpoint
    {
        public bool SupportsOneWay => true;
        public ValueTask<BrainPublicKeys?> GetRecipientKeysAsync(BrainId targetBrain, CancellationToken ct)
            => keyDirectory.GetPinnedKeysAsync(targetBrain, ct);
        public Task<BrainEnvelope> SendAndWaitReplyAsync(BrainEnvelope envelope, CancellationToken ct)
            => DeliverAsync(directMesh, relayProvider, envelope, waitForReply: true, ct).AsTask();
        public async Task SendOneWayAsync(BrainEnvelope envelope, CancellationToken ct)
            => _ = await DeliverAsync(directMesh, relayProvider, envelope, waitForReply: false, ct).ConfigureAwait(false);
        public bool? IsRemote(BrainId brain) => IsRemoteBrain(brain, directMesh, relayProvider, localBrain, callers);
        public bool IncludeSenderPublicKeys(NeuronId target, RuntimeInvocation call, Caller caller)
            => IsFriendHandshakeCall(target, call, caller);
    }

    private sealed class KernelBrainEnvelopeTrustVerifier(
        BrainId? localBrain,
        IBrainKeyDirectory directory,
        BrainRelayKeyDirectory? relayDirectory) : IBrainEnvelopeTrustVerifier
    {
        public bool SupportsUnpinnedHandshake => true;
        public bool IsLocalBrain(BrainId brain) => !brain.IsSystem && (localBrain is null || brain == localBrain.Value);
        public ValueTask<BrainPublicKeys?> GetSenderKeysAsync(BrainId recipient, BrainId sender, CancellationToken ct)
            => relayDirectory is not null ? relayDirectory.GetPinnedKeysForAsync(recipient, sender, ct) : directory.GetPinnedKeysAsync(sender, ct);
        public ValueTask<bool> VerifyCallerAccountAsync(BrainId recipient, BrainId sender, string accountId, CancellationToken ct)
            => relayDirectory is not null ? relayDirectory.VerifyCallerAccountForAsync(recipient, sender, accountId, ct) : ValueTask.FromResult(false);
        public bool AllowUnpinnedHandshake(BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderKeys)
            => IsAllowedUnpinnedFriendHandshake(envelope, request, senderKeys);
    }

    private sealed class KernelBrainEnvelopeDispatcher(IServiceProvider sp) : IBrainEnvelopeDispatcher
    {
        public Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken ct)
            => ContractBridgeRuntimeInvoker.InvokeLocalAsync(sp, target, call, ct);
        public Task PostAsync(NeuronId target, RuntimeInvocation call)
            => ContractBridgeRuntimeInvoker.InvokeLocalAsync(sp, target, call, CancellationToken.None);
    }

    internal static bool IsFriendHandshakeCall(NeuronId target, RuntimeInvocation call, Caller caller)
        => target == FriendsDefaults.Id(target.Brain.Value)
            && string.Equals(call.Method, nameof(IFriends.Accepted), StringComparison.Ordinal)
            && caller.Via is { } via
            && via == FriendsDefaults.Id(caller.Brain.Value);

    internal static bool IsAllowedUnpinnedFriendHandshake(BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderPublicKeys)
    {
        if (request.Target != FriendsDefaults.Id(envelope.To.Value)
            || !string.Equals(request.Call.Method, nameof(IFriends.Accepted), StringComparison.Ordinal)
            || request.ViaProvenance is not { } viaProof
            || viaProof.Via != FriendsDefaults.Id(envelope.From.Value)
            || request.Call.Arguments is not { Length: >= 3 })
        {
            return false;
        }

        try
        {
            if (RuntimeProtocol.Deserialize(request.Call.Arguments[2], typeof(BrainPublicKeys)) is not BrainPublicKeys argPublicKeys) { return false; }
            BrainPublicKeyValidation.ValidateNistP256(argPublicKeys);
            return senderPublicKeys.Matches(argPublicKeys);
        }
        catch (Exception error) when (error is JsonException or CryptographicException or NotSupportedException)
        {
            return false;
        }
    }
}

public static class ContractBridgeRuntimeInvoker
{
    public static async Task<JsonElement?> InvokeLocalAsync(
        IServiceProvider services,
        NeuronId target,
        RuntimeInvocation call,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(call);

        var assemblies = services.GetService<IntoChat.Sdk.Sandbox.Hosting.IContractAssemblySource>();
        var contractType = ContractGrainBridge.FindContractType(call.Contract)
            ?? ContractGrainBridge.FindContractType(target.Type)
            ?? IntoChat.Host.Http.Surface.LoadedContracts.TryFind(call.Contract, assemblies)
            ?? IntoChat.Host.Http.Surface.LoadedContracts.TryFindInterface(call.Contract, assemblies)
            ?? throw new NotSupportedException($"Contract '{call.Contract}' is not registered in ContractGrainBridge.");

        var catalog = IntoChat.Kernel.CallCatalog.GetOrCreate(contractType);
        var descriptor = catalog.Descriptors.FirstOrDefault(d =>
            string.Equals(d.MethodName, call.Method, StringComparison.Ordinal)
            && d.Arity == call.Arguments.Length)
            ?? catalog.Descriptors.FirstOrDefault(d => string.Equals(d.MethodName, call.Method, StringComparison.Ordinal))
            ?? throw new NotSupportedException($"Method '{call.Method}' was not found on contract '{contractType.FullName}'.");

        var gate = services.GetService<AccessGate>()
            ?? new AccessGate(
                services.GetService<ICallerAmbient>() ?? IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.Instance,
                services.GetService<IAppGrantStore>());
        await gate.Admit(target, descriptor, cancellationToken).ConfigureAwait(false);

        if (!ContractGrainBridge.TryResolve(services, contractType, target, out var instance) || instance is null)
        {
            throw new NotSupportedException($"No bridged grain or service is registered for '{contractType.FullName}' ({target}).");
        }

        return await descriptor.InvokeAsync(instance, call.Arguments, cancellationToken).ConfigureAwait(false);
    }
}
