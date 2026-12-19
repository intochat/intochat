using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Hooks;

internal readonly record struct HookFields(string? Id, string? Url, string[] ProcessedDeliveries);

internal abstract partial class HookedConnectionNeuron<TState>(ILogger? logger = null) : ConnectionNeuron<TState>
    where TState : ConnectionState, new()
{
    internal const string HookSecretName = "hook";
    internal const int MaxProcessedDeliveries = 512;

    protected ILogger Logger { get; } = logger ?? NullLogger.Instance;

    protected abstract HookOwners Owners { get; }

    protected abstract HookFields Hook { get; }

    protected abstract bool CanHook { get; }

    protected virtual bool OwnsHook => true;

    protected abstract TState WithNewHook(IReadOnlyDictionary<string, SealedSecret> secrets, string hook);

    protected abstract Task RegisterHookAsync(Uri url);

    protected abstract Task CatchUpAsync();

    protected virtual Task<bool> RefreshFailedAsync(Exception error) => Task.FromResult(false);

    protected async Task RefreshHookAsync(bool force)
    {
        if (!CanHook) { return; }
        try
        {
            if (OwnsHook && ServiceProvider?.GetService(typeof(PublicIngress)) is PublicIngress ingress)
            {
                await EnsureHookIdAsync().ConfigureAwait(true);
                ingress.Demand();
                if (ingress.BaseUrl is { } baseUrl)
                {
                    var url = WebhookRoutes.UrlFor(baseUrl, Owners.Module, Hook.Id!);
                    if (force || !string.Equals(Hook.Url, url.AbsoluteUri, StringComparison.Ordinal))
                    {
                        await RegisterHookAsync(url).ConfigureAwait(true);
                    }
                }
            }
            await CatchUpAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (!await RefreshFailedAsync(error).ConfigureAwait(true))
            {
                WarnHookRefreshFailed(Logger, error, FullKey);
            }
        }
    }

    protected Task<string> OpenHookSecretAsync() => OpenSecretAsync(Snapshot.Secrets[HookSecretName]);

    protected async Task<WebhookOutcome?> VerifyHookAsync(WebhookScheme scheme, string hook, string? signature, byte[] body)
    {
        if (!string.Equals(hook, Hook.Id, StringComparison.Ordinal) || !Snapshot.Secrets.TryGetValue(HookSecretName, out var sealedSecret))
        {
            return WebhookOutcome.Unknown;
        }
        var secret = await OpenSecretAsync(sealedSecret).ConfigureAwait(true);
        return WebhookSignature.Holds(scheme, signature, body, WebhookSignature.SecretBytes(secret)) ? null : WebhookOutcome.Refused;
    }

    protected bool Processed(string deliveryId) => Hook.ProcessedDeliveries.Contains(deliveryId, StringComparer.Ordinal);

    protected string[] ProcessedWith(string deliveryId) => [.. Hook.ProcessedDeliveries.Append(deliveryId).TakeLast(MaxProcessedDeliveries)];

    protected Task ForgetHookAsync()
        => Hook.Id is { Length: > 0 } hook ? Owners.RemoveHookAsync(ServiceProvider, FullKey, hook) : Task.CompletedTask;

    private async Task EnsureHookIdAsync()
    {
        if (Hook.Id is { Length: > 0 } && Snapshot.Secrets.ContainsKey(HookSecretName)) { return; }
        var hook = WebhookRoutes.NewHook();
        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal)
        {
            [HookSecretName] = await SealSecretAsync(HookSecretName, WebhookRoutes.NewSecret()).ConfigureAwait(true),
        };
        await SaveQuietly(WithNewHook(secrets, hook)).ConfigureAwait(true);
        await Owners.AddHookAsync(ServiceProvider, FullKey, hook).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing the hook of {ConnectionKey} failed; the next start or URL change tries again.")]
    private static partial void WarnHookRefreshFailed(ILogger logger, Exception exception, string connectionKey);
}
