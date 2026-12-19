using System.Diagnostics.CodeAnalysis;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Connections;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Integrations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Integrations;

internal static class IntegrationOperatorGate
{
    public static bool Allows(Caller? caller, AuthOptions auth)
    {
        ArgumentNullException.ThrowIfNull(auth);
        if (caller is not { Actor: Actor.Person person } || !caller.IsPersonInPerson(caller.Brain)) { return false; }

        if (!string.IsNullOrEmpty(auth.Username) && !string.IsNullOrEmpty(auth.Password))
        {
            return string.Equals(person.Principal, auth.Username, StringComparison.Ordinal);
        }

        return auth.Posture == IdentityPosture.Open && string.Equals(person.Principal, AccountSession.DefaultLogin, StringComparison.Ordinal);
    }
}

internal sealed class DeploymentCredentials(AuthorityNeurons neurons) : IDeploymentCredentials
{
    public async Task<IntegrationSnapshot> ReadAsync(string integrationId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(integrationId);
        using var own = neurons.Own();
        return await neurons.Integration(integrationId).Read().WaitAsync(ct).ConfigureAwait(false);
    }
}

internal sealed class Capabilities(IEnumerable<ICapabilitySource> sources) : ICapabilities
{
    public async Task<IntegrationCapability[]> List(string? kind = null, CancellationToken ct = default)
    {
        var derived = new List<IntegrationCapability>();
        foreach (var source in sources) { derived.AddRange(await source.Derive(ct)); }

        return [.. derived.Where(capability => kind is null || capability.Kind == kind)
            .OrderBy(capability => capability.IntegrationId, StringComparer.Ordinal)
            .ThenBy(capability => capability.Id, StringComparer.Ordinal)];
    }
}

internal static class CapabilityEndpoints
{
    internal static void MapCapabilities(this IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/integrations");
        group.MapGet("/capabilities", async (string? kind, [FromServices] ICapabilities capabilities, CancellationToken cancellationToken) =>
            Results.Ok(await capabilities.List(kind, cancellationToken)));
    }
}

internal static class IntegrationCatalogEndpoints
{
    internal static void MapIntegrations(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/connectors", async (HttpContext context, [FromServices] ConnectorCatalog catalog, CancellationToken cancellationToken) =>
            HttpCaller.Current(context) is not null
                ? Results.Ok((await catalog.ListAsync(cancellationToken)).Where(entry => ConnectionGrains.IsConnector(context.RequestServices, entry.Id)).ToArray())
                : Results.Unauthorized())
            .WithMetadata(GuestSurface.Door.Instance);

        var group = endpoints.MapGroup("/integrations");
        group.AddEndpointFilter(async (context, next) =>
            HttpCaller.Current(context.HttpContext) is not null ? await next(context) : Results.Unauthorized());
        group.MapGet("", (HttpContext http, [FromServices] IReadOnlyList<IntegrationSchema> definitions, [FromServices] AuthorityNeurons neurons,
            [FromServices] IOptions<AuthOptions> auth, CancellationToken ct) =>
            IntegrationOperatorGate.Allows(HttpCaller.Current(http), auth.Value)
                ? IntegrationCatalog.ListAsync(definitions, neurons, ct).ContinueWith(static t => Results.Ok(t.Result), ct, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default)
                : Task.FromResult(Results.StatusCode(StatusCodes.Status403Forbidden)));
        group.MapPost("/{id}/registration", ConfigureRegistrationAsync);
        group.MapDelete("/{id}/registration/{field}", ClearRegistrationFieldAsync);
    }

    private static async Task<IResult> ConfigureRegistrationAsync(
        string id, ConfigureRegistrationInput body, HttpContext http, [FromServices] IOptions<AuthOptions> auth,
        [FromServices] IReadOnlyList<IntegrationSchema> definitions, [FromServices] AuthorityNeurons neurons)
    {
        if (!IntegrationOperatorGate.Allows(HttpCaller.Current(http), auth.Value)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (!definitions.Any(definition => definition.Id == id)) { return Results.NotFound(); }
        try
        {
            return Results.Ok(await neurons.Integration(id).Configure(new ConfigureIntegration { Values = body.Values ?? [] }));
        }
        catch (ArgumentException error)
        {
            return Results.Json(new IdentityErrorPayload(error.Message), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static async Task<IResult> ClearRegistrationFieldAsync(
        string id, string field, HttpContext http, [FromServices] IOptions<AuthOptions> auth,
        [FromServices] IReadOnlyList<IntegrationSchema> definitions, [FromServices] AuthorityNeurons neurons)
    {
        if (!IntegrationOperatorGate.Allows(HttpCaller.Current(http), auth.Value)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (!definitions.Any(definition => definition.Id == id)) { return Results.NotFound(); }
        try
        {
            return Results.Ok(await neurons.Integration(id).Clear(field));
        }
        catch (ArgumentException error)
        {
            return Results.Json(new IdentityErrorPayload(error.Message), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}

internal sealed class OsOAuthIntegrationResolver(AuthorityNeurons neurons, IReadOnlyList<IntegrationSchema> schemas, EdgeAuthority edge) : IOAuthIntegrationResolver
{
    public IIntegrationHandle Get(string integrationId) => new IntegrationHandle(integrationId, neurons, schemas, edge);
}

internal sealed class ModuleIntegrations<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)] TModule>(
    IServiceProvider services, ModuleInventory inventory) : IModuleIntegrations<TModule> where TModule : class
{
    public IIntegrationHandle Get(string integrationId)
    {
        if (!inventory.Types.Contains(typeof(TModule)) || !(IntegrationDiscovery.Declared(typeof(TModule)).Any(s => s.Id == integrationId)
            || ConnectorDefinition.DeclaredBy(typeof(TModule))
                .Any(c => c.RequiredIntegrations.Contains(integrationId, StringComparer.Ordinal) || c.OptionalIntegrations.Contains(integrationId, StringComparer.Ordinal))))
        {
            throw new UnauthorizedAccessException($"Module '{typeof(TModule).Name}' has not declared Integration '{integrationId}'.");
        }

        return new IntegrationHandle(integrationId, services.GetRequiredService<AuthorityNeurons>(), services.GetRequiredService<IReadOnlyList<IntegrationSchema>>(), services.GetRequiredService<EdgeAuthority>());
    }
}

internal sealed class IntegrationHandle(string integrationId, AuthorityNeurons neurons, IReadOnlyList<IntegrationSchema> schemas, EdgeAuthority edge) : IIntegrationHandle
{
    public string IntegrationId => integrationId;
    private IIntegration Integration => neurons.Integration(integrationId);

    public async Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        using var own = neurons.Own();
        return await Integration.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!schemas.Any(s => s.Id == integrationId && s.SecretFields.Concat(s.OptionalSecretFields).Contains(field, StringComparer.Ordinal)))
        {
            throw new UnauthorizedAccessException("The requested secret field is not declared by this Integration.");
        }

        var released = await ReleaseAsync(cancellationToken).ConfigureAwait(false);
        return released.Values[field];
    }

    public async Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await edge.AsKernel(BrainId.Kernel, () => Integration.Release().WaitAsync(cancellationToken)).ConfigureAwait(false);
    }
}

internal sealed class IntegrationSeeder(ConnectorCatalog? connectors = null, IEnumerable<IIntegrationStartup>? consumers = null) : IStartupTask
{
    public async Task Execute(CancellationToken cancellationToken)
    {
        foreach (var consumer in consumers ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            await consumer.InitializeAsync(cancellationToken);
        }

        if (connectors is not null) { await connectors.ListAsync(cancellationToken); }
    }
}
