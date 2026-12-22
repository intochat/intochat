using IntoChat.OS.Capabilities.Compute;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Google.Auth;
using IntoChat.OS.Modules.Options;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

public static class GmailHosting
{
    public static IReadOnlyList<IntoChat.OS.Limits.ActionDescriptor> Actions { get; } = [new("gmail.draft.create", "create a mail draft", null)];

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("google-pubsub", "Google Pub/Sub push")
        .RequiresSetting("Audience")
        .RequiresSetting("ServiceAccountEmail")
        .RequiresSetting("TopicName");

    public const string ClockKey = "google-gmail";
    public const string WatchPath = "/google/gmail/watch";

    public static ConnectorDefinition[] Connectors => [Gmail];

    public static ConnectorDefinition Gmail { get; } = new("gmail", "Gmail", ["google-oauth", "google-oauth-compose"], ["google-oauth"])
    {
        OptionalIntegrations = ["google-pubsub"],
        Neurons = [typeof(IGmail)],
        Signals = [typeof(MailReceived)],
        OAuthMethods = [GoogleAuth.OAuth("google-oauth", [GmailScopes.Read]),
            GoogleAuth.OAuth("google-oauth-compose", [GmailScopes.Read, "https://www.googleapis.com/auth/gmail.compose"])],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ModulePriceLists.AddModulePriceList<GooglePriceList>(services, "gmail", [
            new ExternalOperationDescriptor(GoogleOperations.Profile, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.ListMessages, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.Metadata, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.Message, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.CreateDraft, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.History, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.Watch, "google-oauth", "request"),
            new ExternalOperationDescriptor(GoogleOperations.Stop, "google-oauth", "request"),
        ]);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddKeyedSingleton(ClockKey, TimeProvider.System);
        services.TryAddSingleton(configuration.GetModuleOptions<GmailModuleOptions>("gmail"));
        services.TryAddSingleton<IGmailPushAuthenticator, GmailPushAuthenticator>();
        services.TryAddSingleton<IGmailApi>(static provider => new GmailApi(
            provider.GetRequiredService<IHttpClientFactory>(),
            provider.GetRequiredService<GmailModuleOptions>(),
            provider.GetRequiredKeyedService<TimeProvider>(ClockKey),
            provider.GetRequiredService<ILogger<GmailApi>>()));
        GoogleAuth.Require(services, "gmail");
    }
}
