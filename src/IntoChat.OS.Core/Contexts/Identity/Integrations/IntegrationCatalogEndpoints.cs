using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using global::Microsoft.AspNetCore.Builder;
using global::Microsoft.AspNetCore.Http;
using global::Microsoft.AspNetCore.Mvc;
using global::Microsoft.AspNetCore.Routing;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Connections;

namespace IntoChat.OS.Modules.Identity.Integrations;

internal static class IntegrationCatalogEndpoints
{
    internal static void MapIntegrations(this IEndpointRouteBuilder endpoints)
    {
        // The shell picks from this list, so a connector no connection neuron serves is not offered to it.
        endpoints.MapGet("/connectors", async (HttpContext context, [FromServices] ConnectorCatalog catalog, CancellationToken cancellationToken) =>
            HttpCaller.Current(context) is not null
                ? Results.Ok((await catalog.ListAsync(cancellationToken)).Where(entry => ConnectionGrains.IsConnector(context.RequestServices, entry.Id)).ToArray())
                : Results.Unauthorized())
            .WithMetadata(IntoChat.OS.Modules.Identity.Contracts.Accounts.GuestSurface.Door.Instance);

        // Deliberately not brain-scoped: registrations are deployment info, not workspace data.
        var group = endpoints.MapGroup("/integrations");
        group.AddEndpointFilter(async (context, next) =>
            HttpCaller.Current(context.HttpContext) is not null ? await next(context) : Results.Unauthorized());

        group.MapGet("", async (HttpContext http, [FromServices] IReadOnlyList<IntegrationSchema> definitions, [FromServices] AuthorityNeurons neurons,
            [FromServices] global::Microsoft.Extensions.Options.IOptions<IntoChat.OS.Modules.Identity.Accounts.AuthOptions> auth, CancellationToken cancellationToken) =>
            IntegrationOperatorGate.Allows(HttpCaller.Current(http), auth.Value)
                ? Results.Ok(await IntegrationCatalog.ListAsync(definitions, neurons, cancellationToken))
                : Results.StatusCode(StatusCodes.Status403Forbidden));

        group.MapPost("/{id}/registration", async (string id, ConfigureRegistrationInput body, HttpContext http, [FromServices] global::Microsoft.Extensions.Options.IOptions<IntoChat.OS.Modules.Identity.Accounts.AuthOptions> auth,
            [FromServices] IReadOnlyList<IntegrationSchema> definitions, [FromServices] AuthorityNeurons neurons) =>
        {
            if (!IntegrationOperatorGate.Allows(HttpCaller.Current(http), auth.Value)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
            if (!definitions.Any(definition => definition.Id == id)) { return Results.NotFound(); }
            try
            {
                var registration = neurons.Integration(id);
                return Results.Ok(await registration.Configure(new ConfigureIntegration { Values = body.Values ?? [] }));
            }
            catch (ArgumentException error)
            {
                return Results.BadRequest(new { error = error.Message });
            }
        });

        group.MapDelete("/{id}/registration/{field}", async (string id, string field, HttpContext http, [FromServices] global::Microsoft.Extensions.Options.IOptions<IntoChat.OS.Modules.Identity.Accounts.AuthOptions> auth,
            [FromServices] IReadOnlyList<IntegrationSchema> definitions, [FromServices] AuthorityNeurons neurons) =>
        {
            if (!IntegrationOperatorGate.Allows(HttpCaller.Current(http), auth.Value)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
            if (!definitions.Any(definition => definition.Id == id)) { return Results.NotFound(); }
            try
            {
                return Results.Ok(await neurons.Integration(id).Clear(field));
            }
            catch (ArgumentException error)
            {
                return Results.BadRequest(new { error = error.Message });
            }
        });
    }
}
