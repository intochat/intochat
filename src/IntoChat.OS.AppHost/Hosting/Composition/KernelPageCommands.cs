using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Log;
using IntoChat.OS.Modules.Devices.Aspire.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Aspire.Hosting;

#pragma warning disable ASPIREINTERACTION001 // IInteractionService: the sign-in link appears in a dashboard dialog only.

// DevUI and the Orleans Dashboard admit a signed-in caller only, and a dashboard link carries no session. On an Open-posture run
// the kernel resource offers "Open DevUI" and "Open Orleans Dashboard": a click mints a single-use launch ticket (30 s, bound to
// the page) from the kernel with this run's presence proof, and shows the sign-in link in a dashboard dialog only. The command
// returns no data and is not offered to API clients, so no URL, argument, console line or command result carries a credential.
internal static class KernelPageCommands
{
    // WebViewTicketEndpoints.MintPath in the kernel (KernelPageCommandFacts keeps them equal).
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

        foreach (var (name, title, target) in Pages)
        {
            silo.WithGovernedCommand(name, title, CommandAudience.PersonOnly, context => OpenAsync(silo, os, title, target, context), new CommandOptions
            {
                IconName = "Open",
                Visibility = ResourceCommandVisibility.UI,
                UpdateState = static context =>
                    string.Equals(context.ResourceSnapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
                        ? ResourceCommandState.Enabled
                        : ResourceCommandState.Disabled,
            });
        }
        return silo;
    }

    private static async Task<ExecuteCommandResult> OpenAsync<T>(IResourceBuilder<T> silo, IntoChatOSBuilder os, string title, string target,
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

        var kernel = new Uri(silo.GetEndpoint("http").Url);
        string enterUrl;
        try
        {
            using var http = new HttpClient { BaseAddress = kernel, Timeout = TimeSpan.FromSeconds(10) };
            using var request = new HttpRequestMessage(HttpMethod.Post, TicketMintPath) { Content = JsonContent.Create(new { target }) };
            request.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, proof);
            using var response = await http.SendAsync(request, context.CancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return CommandResults.Failure($"The kernel refused a sign-in ticket ({(int)response.StatusCode}).");
            }
            var minted = await response.Content.ReadFromJsonAsync<MintedTicket>(context.CancellationToken).ConfigureAwait(false);
            if (minted?.EnterUrl is not { Length: > 0 } relative || !relative.StartsWith('/'))
            {
                return CommandResults.Failure("The kernel answered without a sign-in ticket.");
            }
            enterUrl = new Uri(kernel, relative).AbsoluteUri;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            context.Logger.LogSwallowed(error, $"minting a {title} sign-in ticket");
            return CommandResults.Failure("The kernel did not answer: " + error.Message);
        }

        // The dialog is the only place the link appears; the command completes without waiting for it to close.
        _ = ShowAsync(interactions, title, enterUrl, context.Logger);
        return CommandResults.Success();
    }

    private static async Task ShowAsync(IInteractionService interactions, string title, string enterUrl, ILogger logger)
    {
        try
        {
            await interactions.PromptMessageBoxAsync(title,
                $"[{title}]({enterUrl})\n\nThis link signs you in once and expires in 30 seconds.",
                new MessageBoxInteractionOptions { EnableMessageMarkdown = true, PrimaryButtonText = "Close" }).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException)
        {
            logger.LogSwallowed(error, $"showing the {title} sign-in link");
        }
    }

    private sealed record MintedTicket(string? EnterUrl);
}
#pragma warning restore ASPIREINTERACTION001
