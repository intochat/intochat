using System.Net;
using DigitalBrain.Modules.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Surface;

// The ingress is trusted only when an operator has named its proxy or network. Empty lists ignore forwarding.
// Keys under the section: ForwardLimit (1-5), KnownProxies[], KnownNetworks[] (CIDR), AllowedHosts[] (exact host names).
public sealed class ForwardedHeadersSetup(IConfiguration configuration, string? section = null) : IStartupFilter
{
    public static string DefaultSection => $"{ModuleConfigurationOptions.Current.Root}:ForwardedHeaders";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseForwardedHeaders(CreateOptions(configuration, section));
        next(app);
    };

    public static ForwardedHeadersOptions CreateOptions(IConfiguration configuration, string? section = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var resolvedSection = section ?? DefaultSection;
        var options = new ForwardedHeadersOptions { ForwardLimit = 1 };
        var hasConfiguredLimit = false;
        if (configuration[resolvedSection + ":ForwardLimit"] is { } configuredLimit)
        {
            if (!int.TryParse(configuredLimit, out var limit) || limit is < 1 or > 5)
            {
                throw new InvalidOperationException($"{resolvedSection}:ForwardLimit must be between 1 and 5.");
            }
            options.ForwardLimit = limit;
            hasConfiguredLimit = true;
        }
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var item in configuration.GetSection(resolvedSection + ":KnownProxies").GetChildren())
        {
            if (!IPAddress.TryParse(item.Value, out var address)) { throw new InvalidOperationException($"Invalid {resolvedSection}:KnownProxies entry."); }
            options.KnownProxies.Add(address);
        }
        foreach (var item in configuration.GetSection(resolvedSection + ":KnownNetworks").GetChildren())
        {
            if (!System.Net.IPNetwork.TryParse(item.Value, out var network)) { throw new InvalidOperationException($"Invalid {resolvedSection}:KnownNetworks entry."); }
            options.KnownIPNetworks.Add(network);
        }
        foreach (var item in configuration.GetSection(resolvedSection + ":AllowedHosts").GetChildren())
        {
            if (string.IsNullOrWhiteSpace(item.Value) || Uri.CheckHostName(item.Value) == UriHostNameType.Unknown || item.Value.Contains('*'))
            {
                throw new InvalidOperationException($"{resolvedSection}:AllowedHosts entries must be explicit host names.");
            }
            options.AllowedHosts.Add(item.Value);
        }
        if (hasConfiguredLimit || options.KnownProxies.Count > 0 || options.KnownIPNetworks.Count > 0)
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // A front proxy may route the upstream Host to the backend name. Restore a public Host only when
            // the exact host name is pinned; an empty allowlist never enables forwarded Host.
            if (options.AllowedHosts.Count > 0) { options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost; }
        }
        return options;
    }
}

public static class ProblemDetailsExceptionHandling
{
    public static IApplicationBuilder UseProblemDetailsExceptionHandler(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseExceptionHandler(static errorApp =>
        {
            errorApp.Run(static async context =>
            {
                var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
                var statusCode = exception switch
                {
                    UnauthorizedAccessException => Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden,
                    ArgumentException => Microsoft.AspNetCore.Http.StatusCodes.Status400BadRequest,
                    KeyNotFoundException => Microsoft.AspNetCore.Http.StatusCodes.Status404NotFound,
                    _ => Microsoft.AspNetCore.Http.StatusCodes.Status500InternalServerError,
                };

                var title = statusCode switch
                {
                    Microsoft.AspNetCore.Http.StatusCodes.Status400BadRequest => "Bad Request",
                    Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden => "Forbidden",
                    Microsoft.AspNetCore.Http.StatusCodes.Status404NotFound => "Not Found",
                    _ => "An unexpected error occurred.",
                };

                var detail = statusCode == Microsoft.AspNetCore.Http.StatusCodes.Status500InternalServerError
                    ? "An unexpected server error occurred."
                    : exception?.Message;

                await Microsoft.AspNetCore.Http.Results.Problem(
                    detail: detail,
                    instance: context.Request.Path,
                    statusCode: statusCode,
                    title: title).ExecuteAsync(context).ConfigureAwait(false);
            });
        });
    }
}

public static class ForwardedHeadersHosting
{
    private sealed class Registration(string? section)
    {
        public string? Section { get; } = section;
    }

    // Applies forwarded headers first in the pipeline, from the named configuration section.
    public static IServiceCollection AddForwardedHeadersSetup(this IServiceCollection services, string? section = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(descriptor => descriptor.ImplementationInstance is Registration existing
            && string.Equals(existing.Section, section, StringComparison.Ordinal)))
        {
            return services;
        }

        services.AddSingleton(new Registration(section));
        return services.AddSingleton<IStartupFilter>(sp => new ForwardedHeadersSetup(sp.GetRequiredService<IConfiguration>(), section));
    }
}
