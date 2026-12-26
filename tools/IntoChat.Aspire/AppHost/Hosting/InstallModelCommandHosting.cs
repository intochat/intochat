using System.Buffers.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Host.Configuration;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Hosting;

internal sealed record DeviceThisPayload(string? MachineId);

internal sealed record DeviceInstallPayload(string Model);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(DeviceThisPayload))]
[JsonSerializable(typeof(DeviceInstallPayload))]
internal sealed partial class InstallModelCommandJson : JsonSerializerContext;

public static class InstallModelCommandHosting
{
    public const string InstallModelCommandName = "install-model";
    internal static readonly string DevicesSectionKey = $"{SoftwareConfiguration.Section("intochat", "assistant")}:Devices";
    internal static readonly string OllamaEndpointKey = $"{DevicesSectionKey}:Ollama:Endpoint";
    internal static readonly string PrefetchSectionKey = $"{DevicesSectionKey}:Prefetch";

    public static IResourceBuilder<TResource> WithInstallModelCommand<TResource>(
        this IResourceBuilder<TResource> builder,
        IntoChatOSBuilder? brain = null)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Resource.Annotations.OfType<ResourceCommandAnnotation>()
            .Any(static a => string.Equals(a.Name, InstallModelCommandName, StringComparison.Ordinal)))
        {
            return builder;
        }

        builder.ApplicationBuilder.Services.AddHttpClient();
        return builder.WithGovernedCommand(
            InstallModelCommandName,
            "Install model",
            CommandAudience.GuardedConfirmation,
            context => ExecuteInstallCommandAsync(builder, brain, context),
            new CommandOptions
            {
                IconName = "ArrowDownload",
                UpdateState = static context =>
                    string.Equals(context.ResourceSnapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
                        ? ResourceCommandState.Enabled
                        : ResourceCommandState.Disabled,
            });
    }

    private static async Task<ExecuteCommandResult> ExecuteInstallCommandAsync<TResource>(IResourceBuilder<TResource> builder, IntoChatOSBuilder? brain, ExecuteCommandContext context)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        var ct = context.CancellationToken;
        var defaultModel = await ResolveFirstPrefetchModelAsync(builder, brain, ct).ConfigureAwait(false);
        var modelId = await ResolveModelIdAsync(context.Services, defaultModel, ct).ConfigureAwait(false);
        if (modelId is null) { return CommandResults.Success(); }
        if (string.IsNullOrWhiteSpace(modelId)) { return CommandResults.Failure("No model id provided and no Prefetch model configured."); }

        var endpoint = builder.GetEndpoint("http");
        if (!endpoint.IsAllocated || !Uri.TryCreate(endpoint.Url, UriKind.Absolute, out var kernelUri))
        {
            return CommandResults.Failure("Kernel HTTP endpoint is not allocated.");
        }

        try
        {
            using var http = context.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            http.BaseAddress = kernelUri;
            http.Timeout = TimeSpan.FromSeconds(15);
            return await ForwardInstallAsync(http, modelId, ResolvePresenceToken(brain), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            context.Logger.LogWarning(ex, "AppHost install-model command failed for '{ModelId}'.", modelId);
            return CommandResults.Failure(ex.Message);
        }
    }

    internal static async Task<ExecuteCommandResult> ForwardInstallAsync(HttpClient http, string modelId, string? presenceToken, CancellationToken ct)
    {
        const string thisPath = "/brains/owner/devices/this";
        using var thisRequest = new HttpRequestMessage(HttpMethod.Get, thisPath);
        AttachPresence(thisRequest, presenceToken);
        using var thisResponse = await http.SendAsync(thisRequest, ct).ConfigureAwait(false);
        if (!thisResponse.IsSuccessStatusCode) { return CommandResults.Failure($"GET {thisPath} returned {(int)thisResponse.StatusCode} {thisResponse.ReasonPhrase}."); }

        var payload = await thisResponse.Content.ReadFromJsonAsync(InstallModelCommandJson.Default.DeviceThisPayload, ct).ConfigureAwait(false);
        if (payload is null || string.IsNullOrWhiteSpace(payload.MachineId)) { return CommandResults.Failure($"Kernel returned no machine id from {thisPath}."); }

        var installPath = $"/brains/owner/devices/{Uri.EscapeDataString(payload.MachineId.Trim())}/install";
        using var installRequest = new HttpRequestMessage(HttpMethod.Post, installPath) { Content = JsonContent.Create(new DeviceInstallPayload(modelId.Trim()), InstallModelCommandJson.Default.DeviceInstallPayload) };
        AttachPresence(installRequest, presenceToken);
        using var installResponse = await http.SendAsync(installRequest, ct).ConfigureAwait(false);
        if (!installResponse.IsSuccessStatusCode)
        {
            var body = await installResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return CommandResults.Failure($"POST {installPath} returned {(int)installResponse.StatusCode}: {body}");
        }

        return CommandResults.Success();
    }

    private static void AttachPresence(HttpRequestMessage request, string? presenceToken)
    {
        if (!string.IsNullOrWhiteSpace(presenceToken))
        {
            request.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, presenceToken.Trim());
        }
    }

    private static async Task<string?> ResolveModelIdAsync(IServiceProvider services, string? defaultModel, CancellationToken ct)
    {
        var interaction = services.GetService<IInteractionService>();
        if (interaction is not { IsAvailable: true })
        {
            return defaultModel ?? string.Empty;
        }

        var result = await interaction.PromptInputAsync(
            "Install model",
            "Enter a model id to queue for download on this device.",
            "Model ID",
            string.IsNullOrWhiteSpace(defaultModel) ? "gemma4:e2b" : defaultModel,
            cancellationToken: ct).ConfigureAwait(false);
        return result.Canceled ? null : result.Data?.Value?.Trim() ?? string.Empty;
    }

    private static async Task<string?> ResolveFirstPrefetchModelAsync<TResource>(
        IResourceBuilder<TResource> builder,
        IntoChatOSBuilder? brain,
        CancellationToken ct)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        var firstKey = $"{PrefetchSectionKey}:0";
        if (brain?.ApplicationBuilder.Configuration[firstKey] is { Length: > 0 } configured)
        {
            return configured.Trim();
        }

        var envName = SoftwareConfiguration.EnvironmentName(firstKey);
        var env = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var envContext = new EnvironmentCallbackContext(builder.ApplicationBuilder.ExecutionContext, builder.Resource, env, ct);
        foreach (var callback in builder.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(envContext).ConfigureAwait(false);
        }

        return env.TryGetValue(envName, out var value) && value?.ToString() is { Length: > 0 } fromEnv ? fromEnv.Trim() : null;
    }

    internal static string? ResolvePresenceToken(IntoChatOSBuilder? brain) => PresenceTokens(brain).FirstOrDefault();

    internal static IEnumerable<string> PresenceTokens(IntoChatOSBuilder? brain)
    {
        if (UiDevHosting.TryGetPresenceToken(brain) is { Length: > 0 } uiToken)
        {
            yield return uiToken;
        }

        var home = brain?.Profile?.Home ?? (brain is not null ? IntoChatOSHome.Resolve(brain.ApplicationBuilder.Configuration) : null);
        if (string.IsNullOrWhiteSpace(home)) { yield break; }

        var path = Path.Combine(home, "run", "presence");
        if (!File.Exists(path)) { yield break; }

        byte[] raw;
        try { raw = File.ReadAllBytes(path); }
        catch (IOException) { yield break; }

        if (raw.Length == PresenceProof.SecretByteCount)
        {
            yield return Base64Url.EncodeToString(raw);
            yield break;
        }

        var text = System.Text.Encoding.ASCII.GetString(raw).Trim();
        if (text.Length > 0)
        {
            yield return text;
        }
    }
}
