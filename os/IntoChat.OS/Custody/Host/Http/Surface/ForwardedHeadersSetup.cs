using System.Net;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Http.Surface;

public sealed class ForwardedHeadersSetup(IConfiguration configuration, string? section = null) : IStartupFilter
{
    public static string DefaultSection => $"{SoftwareConfiguration.Root}:ForwardedHeaders";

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
        var hasConfiguredLimit = TryApplyForwardLimit(configuration, resolvedSection, options);
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        AddKnownProxiesAndNetworks(configuration, resolvedSection, options);
        AddAllowedHosts(configuration, resolvedSection, options);
        if (hasConfiguredLimit || options.KnownProxies.Count > 0 || options.KnownIPNetworks.Count > 0)
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            if (options.AllowedHosts.Count > 0) { options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost; }
        }
        return options;
    }

    private static bool TryApplyForwardLimit(IConfiguration configuration, string resolvedSection, ForwardedHeadersOptions options)
    {
        if (configuration[resolvedSection + ":ForwardLimit"] is not { } configuredLimit) { return false; }
        if (!int.TryParse(configuredLimit, out var limit) || limit is < 1 or > 5)
        {
            throw new InvalidOperationException($"{resolvedSection}:ForwardLimit must be between 1 and 5.");
        }
        options.ForwardLimit = limit;
        return true;
    }

    private static void AddKnownProxiesAndNetworks(IConfiguration configuration, string resolvedSection, ForwardedHeadersOptions options)
    {
        foreach (var item in configuration.GetSection(resolvedSection + ":KnownProxies").GetChildren())
        {
            if (!IPAddress.TryParse(item.Value, out var address)) { throw new InvalidOperationException($"Invalid {resolvedSection}:KnownProxies entry."); }
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            {
                throw new InvalidOperationException($"{resolvedSection}:KnownProxies must not contain a wildcard unspecified address.");
            }
            options.KnownProxies.Add(address);
        }
        foreach (var item in configuration.GetSection(resolvedSection + ":KnownNetworks").GetChildren())
        {
            if (!System.Net.IPNetwork.TryParse(item.Value, out var network)) { throw new InvalidOperationException($"Invalid {resolvedSection}:KnownNetworks entry."); }
            if (network.PrefixLength == 0)
            {
                throw new InvalidOperationException($"{resolvedSection}:KnownNetworks must not contain a /0 wildcard CIDR.");
            }
            options.KnownIPNetworks.Add(network);
        }
    }

    private static void AddAllowedHosts(IConfiguration configuration, string resolvedSection, ForwardedHeadersOptions options)
    {
        foreach (var item in configuration.GetSection(resolvedSection + ":AllowedHosts").GetChildren())
        {
            if (string.IsNullOrWhiteSpace(item.Value) || Uri.CheckHostName(item.Value) == UriHostNameType.Unknown || item.Value.Contains('*'))
            {
                throw new InvalidOperationException($"{resolvedSection}:AllowedHosts entries must be explicit host names.");
            }
            options.AllowedHosts.Add(item.Value);
        }
    }
}

internal sealed class BrainExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (statusCode, title, detail) = MapException(exception);
        await Results.Problem(detail: detail, instance: httpContext.Request.Path, statusCode: statusCode, title: title).ExecuteAsync(httpContext).ConfigureAwait(false);
        return true;
    }

    internal static (int StatusCode, string Title, string? Detail) MapException(Exception? exception)
    {
        var statusCode = exception switch
        {
            UnauthorizedAccessException => StatusCodes.Status403Forbidden,
            ArgumentException => StatusCodes.Status400BadRequest,
            KeyNotFoundException => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status500InternalServerError,
        };
        var title = statusCode switch
        {
            StatusCodes.Status400BadRequest => "Bad Request",
            StatusCodes.Status403Forbidden => "Forbidden",
            StatusCodes.Status404NotFound => "Not Found",
            _ => "An unexpected error occurred.",
        };
        var detail = statusCode == StatusCodes.Status500InternalServerError ? "An unexpected server error occurred." : exception?.Message;
        return (statusCode, title, detail);
    }
}

public static class ProblemDetailsExceptionHandling
{
    public static IApplicationBuilder UseProblemDetailsExceptionHandler(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.ApplicationServices.GetService<IExceptionHandler>() is not null)
        {
            return app.UseExceptionHandler(static _ => { });
        }
        return app.UseExceptionHandler(static errorApp => errorApp.Run(static async context =>
        {
            var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var (statusCode, title, detail) = BrainExceptionHandler.MapException(exception);
            await Results.Problem(detail: detail, instance: context.Request.Path, statusCode: statusCode, title: title).ExecuteAsync(context).ConfigureAwait(false);
        }));
    }
}

public static class ForwardedHeadersHosting
{
    private sealed class Registration(string? section)
    {
        public string? Section { get; } = section;
    }

    public static IServiceCollection AddForwardedHeadersSetup(this IServiceCollection services, string? section = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ImplementationInstance is Registration existing && string.Equals(existing.Section, section, StringComparison.Ordinal)))
        {
            return services;
        }
        services.AddProblemDetails();
        services.AddExceptionHandler<BrainExceptionHandler>();
        services.AddSingleton(new Registration(section));
        return services.AddSingleton<IStartupFilter>(sp => new ForwardedHeadersSetup(sp.GetRequiredService<IConfiguration>(), section));
    }
}
