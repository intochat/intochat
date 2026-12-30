using System.Text.Json;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Kernel.Mcp;
using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Sandbox;

internal sealed class HttpBehaviorScriptCompiler(
    HttpSandboxWorkerClient worker,
    LocalSandboxProcessHost processHost) : IBehaviorScriptCompiler
{
    public async Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        var (url, key) = await processHost.EnsureWorkerAsync(ct).ConfigureAwait(false);
        var wire = await worker.CompileBehaviorAsync(
            url,
            new CompileScriptWireRequest(scriptId, [new SourceFileEntry($"{scriptId}.cs", csharpSource)], IsPackage: false),
            ct,
            key).ConfigureAwait(false);

        var bytes = string.IsNullOrEmpty(wire.AssemblyBase64) ? [] : Convert.FromBase64String(wire.AssemblyBase64);
        var peErrors = wire.Succeeded && bytes.Length > 0 ? PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(bytes) : [];
        var allErrors = wire.Errors.Concat(peErrors).ToArray();
        var sourceSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(csharpSource ?? string.Empty)));
        var caps = new BehaviorCapabilities(
            scriptId,
            sourceSha256,
            wire.ScopedContracts,
            wire.SubscribedSignals,
            wire.PersonOnlyCalls,
            wire.Succeeded && allErrors.Length == 0,
            allErrors);
        return new BehaviorScriptCompilation(wire.Succeeded && allErrors.Length == 0, bytes, [], caps, allErrors);
    }

    public async Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
    {
        var (url, key) = await processHost.EnsureWorkerAsync(ct).ConfigureAwait(false);
        var entries = package.SourceFiles.Select(static f => new SourceFileEntry(f.Path, f.Code)).ToArray();
        var wire = await worker.CompileBehaviorAsync(
            url,
            new CompileScriptWireRequest(package.Key, entries, IsPackage: true),
            ct,
            key).ConfigureAwait(false);

        var bytes = string.IsNullOrEmpty(wire.AssemblyBase64) ? [] : Convert.FromBase64String(wire.AssemblyBase64);
        var peErrors = wire.Succeeded && bytes.Length > 0 ? PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(bytes) : [];
        var allErrors = wire.Errors.Concat(peErrors).ToArray();
        return new CompiledAppPackage(wire.Succeeded && allErrors.Length == 0, bytes, package, allErrors);
    }
}

internal sealed class HttpSandboxRuntimeBridge(
    HttpSandboxWorkerClient worker,
    LocalSandboxProcessHost processHost,
    AppTokenService appTokens) : ISandboxRuntimeBridge
{
    public async Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        CancellationToken cancellationToken = default)
    {
        var peErrors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(assemblyBytes);
        if (peErrors.Any())
        {
            return new SandboxDeploymentResult(false, string.Join("; ", peErrors), [], [], [], null);
        }

        var (url, key) = await processHost.EnsureWorkerAsync(cancellationToken).ConfigureAwait(false);
        var callbackUrl = worker.ResolveKernelCallbackUrl();
        var appToken = appTokens.Issue(brainId, package.Key);
        var resp = await worker.DeployAsync(
            url,
            new DeployAppRequest(
                brainId,
                package.Key,
                package.Version,
                package.Digest,
                Convert.ToBase64String(assemblyBytes),
                stateJson,
                settingsJson,
                callbackUrl,
                appToken),
            cancellationToken,
            key).ConfigureAwait(false);

        var initialView = string.IsNullOrWhiteSpace(resp.InitialViewJson)
            ? null
            : JsonSerializer.Deserialize(resp.InitialViewJson, KernelMcpJsonContext.Default.View);
        return new SandboxDeploymentResult(true, null, resp.Signals, resp.Schedules, [.. resp.Commands.Select(static c => c.Name)], initialView);
    }

    public Task<SandboxDispatchResult> DispatchSignalAsync(string brainId, string appKey, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => DispatchCoreAsync(brainId, appKey, "signal", signalName, payloadJson, cancellationToken);

    public Task<SandboxDispatchResult> DispatchCommandAsync(string brainId, string appKey, string command, string? payloadJson = null, CancellationToken cancellationToken = default)
        => DispatchCoreAsync(brainId, appKey, "command", command, payloadJson, cancellationToken);

    public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public async Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
    {
        var (url, key) = await processHost.EnsureWorkerAsync(cancellationToken).ConfigureAwait(false);
        _ = await worker.UnloadAsync(url, new UnloadAppRequest(brainId, appKey), cancellationToken, key).ConfigureAwait(false);
    }

    private async Task<SandboxDispatchResult> DispatchCoreAsync(
        string brainId, string appKey, string kind, string name, string? payloadJson, CancellationToken ct)
    {
        var (url, key) = await processHost.EnsureWorkerAsync(ct).ConfigureAwait(false);
        var callbackUrl = worker.ResolveKernelCallbackUrl();
        var appToken = appTokens.Issue(brainId, appKey);
        var resp = await worker.DispatchAsync(
            url,
            new DispatchAppRequest(brainId, appKey, kind, name, payloadJson, null, null, callbackUrl, appToken),
            ct,
            key).ConfigureAwait(false);

        var updatedView = string.IsNullOrWhiteSpace(resp.UpdatedViewJson)
            ? null
            : JsonSerializer.Deserialize(resp.UpdatedViewJson, KernelMcpJsonContext.Default.View);
        return new SandboxDispatchResult(resp.Handled, resp.ResultJson, resp.UpdatedStateJson, updatedView, resp.Error);
    }
}

internal static class KernelSandboxHostingExtensions
{
    public static void AddKernelSandboxBridge(this IServiceCollection services)
    {
        services.AddHttpClient("SandboxWorker");
        services.TryAddSingleton<LocalSandboxProcessHost>();
        services.TryAddSingleton(static sp => new HttpSandboxWorkerClient(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<IOptions<SandboxOptions>>(),
            sp,
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<HttpSandboxWorkerClient>()));
        services.Replace(ServiceDescriptor.Singleton<IBehaviorScriptCompiler, HttpBehaviorScriptCompiler>());
        services.Replace(ServiceDescriptor.Singleton<ISandboxRuntimeBridge, HttpSandboxRuntimeBridge>());
        services.Replace(ServiceDescriptor.Singleton<ISandboxSignalForwarder>(static sp => sp.GetRequiredService<ISandboxRuntimeBridge>()));
    }
}
