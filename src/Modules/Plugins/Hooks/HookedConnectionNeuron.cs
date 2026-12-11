using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Hooks;

// The hook fields of a hooked connection's state (each state keeps its own field ids): the opaque hook id (POST
// /hooks/{connector}/{Id}, its secret sealed in Secrets["hook"]), the URL last registered, and the delivery ids already applied.
internal readonly record struct HookFields(string? Id, string? Url, string[] ProcessedDeliveries);

// A connection that owns one webhook hook: it keeps the hook registered under the kernel's public URL, catches up once after
// a start, a reconnect or a new hook, and checks every signed delivery against its own sealed secret. A connector supplies how
// to register the hook with its service, how to catch up, and how to parse and apply a delivery.
internal abstract class HookedConnectionNeuron<TState>(ILogger? logger = null) : ConnectionNeuron<TState>
    where TState : ConnectionState, new()
{
    internal const string HookSecretName = "hook";
    internal const int MaxProcessedDeliveries = 512;

    protected ILogger Logger { get; } = logger ?? NullLogger.Instance;

    // The connector's hook-owner lists.
    protected abstract HookOwners Owners { get; }

    // The state's hook fields.
    protected abstract HookFields Hook { get; }

    // Whether the connection is far enough along to own a hook at all (connected, and knows what it observes).
    protected abstract bool CanHook { get; }

    // Whether the connection registers a hook of its own; one covered by another route only catches up.
    protected virtual bool OwnsHook => true;

    // The state with a fresh hook (its secret sealed in secrets) and no registered URL.
    protected abstract TState WithNewHook(IReadOnlyDictionary<string, SealedSecret> secrets, string hook);

    // Registers the hook at url with the connector's service; saves HookUrl when it took.
    protected abstract Task RegisterHookAsync(Uri url);

    // Asks for what was missed while the kernel was away, once.
    protected abstract Task CatchUpAsync();

    // A refresh failure the connector handles itself (an expired grant); false logs it and leaves it for the next start.
    protected virtual Task<bool> RefreshFailedAsync(Exception error) => Task.FromResult(false);

    // Keeps the hook pointed at this kernel's public URL (again when forced or the URL changed), then catches up once.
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
                Logger.LogWarning(error, "Refreshing the hook of {ConnectionKey} failed; the next start or URL change tries again.", FullKey);
            }
        }
    }

    // The hook's plaintext secret, for registering it with the connector's service.
    protected Task<string> OpenHookSecretAsync() => OpenSecretAsync(Snapshot.Secrets[HookSecretName]);

    // The signed-delivery prologue: the hook must be this connection's and the signature must hold under its own secret. Null
    // when it does; otherwise the outcome to answer.
    protected async Task<WebhookOutcome?> VerifyHookAsync(WebhookScheme scheme, string hook, string? signature, byte[] body)
    {
        if (!string.Equals(hook, Hook.Id, StringComparison.Ordinal) || !Snapshot.Secrets.TryGetValue(HookSecretName, out var sealedSecret))
        {
            return WebhookOutcome.Unknown;
        }

        var secret = await OpenSecretAsync(sealedSecret).ConfigureAwait(true);
        return WebhookSignature.Holds(scheme, signature, body, WebhookSignature.SecretBytes(secret)) ? null : WebhookOutcome.Refused;
    }

    // Whether a delivery id was already applied.
    protected bool Processed(string deliveryId) => Hook.ProcessedDeliveries.Contains(deliveryId, StringComparer.Ordinal);

    // The processed ring with one more delivery id, bounded.
    protected string[] ProcessedWith(string deliveryId) => [.. Hook.ProcessedDeliveries.Append(deliveryId).TakeLast(MaxProcessedDeliveries)];

    // The hook leaves the owner lists; the caller clears HookId, HookUrl and the sealed secret with the rest of its state.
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
}
