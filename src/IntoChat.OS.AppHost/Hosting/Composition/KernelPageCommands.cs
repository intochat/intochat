using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Devices.Aspire.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Aspire.Hosting;

internal sealed record TicketMintPayload(string Target);

internal sealed record MintedTicketPayload(string? EnterUrl);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TicketMintPayload))]
[JsonSerializable(typeof(MintedTicketPayload))]
internal sealed partial class KernelPageCommandsJson : JsonSerializerContext;

internal static partial class KernelPageCommands
{
    internal const string TicketMintPath = "/auth/webview-ticket";

    internal static readonly (string Name, string Title, string Target)[] Pages =
    [
        ("open-devui", "Open DevUI", "/devui/"),
        ("open-orleans-dashboard", "Open Orleans Dashboard", "/orleans/"),
        ("open-relate-dashboard", "Open RelateDB Studio", "/relate/"),
    ];

    public static IResourceBuilder<T> WithSignedInPageCommands<T>(this IResourceBuilder<T> silo, IntoChatOSBuilder os)
        where T : IResourceWithEndpoints
    {
        if (!os.ApplicationBuilder.ExecutionContext.IsRunMode
            || !string.Equals(AuthPosture.Declared(os.ApplicationBuilder), "Open", StringComparison.OrdinalIgnoreCase))
        {
            return silo;
        }

        os.ApplicationBuilder.Services.AddHttpClient();
        foreach (var (name, title, target) in Pages)
        {
            silo.WithGovernedCommand(name, title, CommandAudience.PersonOnly, context => OpenAsync(silo, os, title, target, context), CreatePageCommandOptions());
        }

        return silo;
    }

    private static CommandOptions CreatePageCommandOptions() => new()
    {
        IconName = "Open",
        Visibility = ResourceCommandVisibility.UI,
        UpdateState = static context =>
            string.Equals(context.ResourceSnapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
                ? ResourceCommandState.Enabled
                : ResourceCommandState.Disabled,
    };

    private static async Task<ExecuteCommandResult> OpenAsync<T>(
        IResourceBuilder<T> silo,
        IntoChatOSBuilder os,
        string title,
        string target,
        ExecuteCommandContext context) where T : IResourceWithEndpoints
    {
        var interactions = context.Services.GetService<IInteractionService>();
        if (interactions is not { IsAvailable: true })
        {
            return CommandResults.Failure("Run this command from the Aspire dashboard.");
        }

        if (DevicesHostingExtensions.ResolvePresenceToken(os) is not { Length: > 0 } proof)
        {
            return CommandResults.Failure("This run has no presence proof to sign in with.");
        }

        var (enterUrl, failure) = await MintTicketAsync(new Uri(silo.GetEndpoint("http").Url), title, target, proof, context).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        _ = ShowAsync(interactions, title, enterUrl!, context.Logger);
        return CommandResults.Success();
    }

    private static async Task<(string? EnterUrl, ExecuteCommandResult? Failure)> MintTicketAsync(Uri kernel, string title, string target, string proof, ExecuteCommandContext context)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
            using var http = context.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(kernel, TicketMintPath)) { Content = JsonContent.Create(new TicketMintPayload(target), KernelPageCommandsJson.Default.TicketMintPayload) };
            request.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, proof);
            using var response = await http.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) { return (null, CommandResults.Failure($"The kernel refused a sign-in ticket ({(int)response.StatusCode}).")); }

            var minted = await response.Content.ReadFromJsonAsync(KernelPageCommandsJson.Default.MintedTicketPayload, timeoutCts.Token).ConfigureAwait(false);
            return minted?.EnterUrl is { Length: > 0 } relative && relative.StartsWith('/')
                ? (new Uri(kernel, relative).AbsoluteUri, null)
                : (null, CommandResults.Failure("The kernel answered without a sign-in ticket."));
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
        {
            Warn_minting_a_sign_in_ticket(context.Logger, error, title);
            return (null, CommandResults.Failure("The kernel did not answer: " + error.Message));
        }
    }

    private static async Task ShowAsync(IInteractionService interactions, string title, string enterUrl, ILogger logger)
    {
        try
        {
            await interactions.PromptMessageBoxAsync(
                title,
                $"[{title}]({enterUrl})\n\nThis link signs you in once and expires in 30 seconds.",
                new MessageBoxInteractionOptions { EnableMessageMarkdown = true, PrimaryButtonText = "Close" }).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException)
        {
            Warn_showing_the_sign_in_link(logger, error, title);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "minting a {title} sign-in ticket")]
    private static partial void Warn_minting_a_sign_in_ticket(ILogger logger, Exception exception, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "showing the {title} sign-in link")]
    private static partial void Warn_showing_the_sign_in_link(ILogger logger, Exception exception, string title);
}
