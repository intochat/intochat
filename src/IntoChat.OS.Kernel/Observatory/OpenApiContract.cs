using Grpc.AspNetCore.Server;
using IntoChat.OS.Host.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace IntoChat.OS.Kernel.Http;

public static class OpenApiContract
{
    public const string DocumentName = "v1";
    public const string UntypedTag = "Untyped";

    public static bool IsGenerating { get; } = string.Equals(
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name,
        "GetDocument.Insider",
        StringComparison.OrdinalIgnoreCase);

    public static void ApplyBuildDefaults(ConfigurationManager configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var home = Path.Combine(Path.GetTempPath(), "intochat-os-openapi");
        Directory.CreateDirectory(home);
        configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
            [IntoChatOSNames.HomeKey] = home,
            [IntoChatOSNames.ShellEnabledKey] = "false",
            [IntoChatOSNames.FrontEnabledKey] = "false",
            ["IntoChatOS:MasterKey"] = Convert.ToBase64String(new byte[32]),
            ["OrleansDashboard:Enabled"] = "false",
            [DevUI.DevUIHosting.EnabledKey] = "false",
        });
    }

    public static IServiceCollection AddOpenApiContract(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = services.AddOpenApi(DocumentName, static options => _ = options.AddDocumentTransformer(static (document, context, _) =>
        {
            document.Info.Title = "IntoChat OS API";
            document.Info.Version = DocumentName;
            document.Servers = [new OpenApiServer { Url = "http://localhost:5310", Description = "A local IntoChat OS kernel" }];
            AddUntypedRoutes(document, context.ApplicationServices.GetRequiredService<EndpointDataSource>());
            Sort(document);
            return Task.CompletedTask;
        }));
        return services;
    }

    private static void AddUntypedRoutes(OpenApiDocument document, EndpointDataSource endpoints)
    {
        document.Paths ??= [];
        var added = false;
        foreach (var endpoint in endpoints.Endpoints.OfType<RouteEndpoint>())
        {
            if (TryAddUntypedEndpoint(document, endpoint))
            {
                added = true;
            }
        }

        if (added)
        {
            document.Tags ??= new HashSet<OpenApiTag>();
            if (!document.Tags.Any(static tag => tag.Name == UntypedTag))
            {
                _ = document.Tags.Add(new OpenApiTag { Name = UntypedTag });
            }
        }
    }

    private static bool TryAddUntypedEndpoint(OpenApiDocument document, RouteEndpoint endpoint)
    {
        if (IsExcludedEndpoint(endpoint) || GetOrCreatePathItem(document, PathOf(endpoint.RoutePattern)) is not { } item)
        {
            return false;
        }

        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } declared
            ? declared
            : [HttpMethods.Get];
        var added = false;
        foreach (var method in methods)
        {
            var verb = HttpMethod.Parse(method);
            if (item.Operations?.ContainsKey(verb) == true)
            {
                continue;
            }

            item.AddOperation(verb, BuildUntypedOperation(document, endpoint.RoutePattern));
            added = true;
        }

        return added;
    }

    private static bool IsExcludedEndpoint(RouteEndpoint endpoint)
    {
        var metadata = endpoint.Metadata;
        return metadata.GetMetadata<IExcludeFromDescriptionMetadata>() is { ExcludeFromDescription: true }
            || metadata.GetMetadata<GrpcMethodMetadata>() is not null
            || endpoint.Order == int.MaxValue
            || endpoint.RoutePattern.RawText is not { } raw
            || raw.Contains("grpcunimplemented", StringComparison.OrdinalIgnoreCase);
    }

    private static OpenApiPathItem? GetOrCreatePathItem(OpenApiDocument document, string path)
    {
        if (!document.Paths.TryGetValue(path, out var existing))
        {
            existing = new OpenApiPathItem();
            document.Paths[path] = existing;
        }

        return existing as OpenApiPathItem;
    }

    private static OpenApiOperation BuildUntypedOperation(OpenApiDocument document, RoutePattern pattern)
        => new()
        {
            Tags = new HashSet<OpenApiTagReference> { new(UntypedTag, document) },
            Parameters =
            [
                .. pattern.Parameters.Select(static parameter => (IOpenApiParameter)new OpenApiParameter
                {
                    Name = parameter.Name,
                    In = ParameterLocation.Path,
                    Required = true,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                })
            ],
            Responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Description = "OK" } },
        };

    private static string PathOf(RoutePattern pattern)
    {
        var segments = pattern.PathSegments.Select(static segment => string.Concat(segment.Parts.Select(static part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart parameter => "{" + parameter.Name + "}",
            _ => string.Empty,
        })));
        return "/" + string.Join('/', segments);
    }

    private static void Sort(OpenApiDocument document)
    {
        if (document.Paths is { } paths)
        {
            var sorted = paths.OrderBy(static entry => entry.Key, StringComparer.Ordinal).ToArray();
            paths.Clear();
            foreach (var (path, item) in sorted)
            {
                paths[path] = item;
                if (item is OpenApiPathItem { Operations: { } operations })
                {
                    SortOperations(operations);
                }
            }
        }

        if (document.Components?.Schemas is { } schemas)
        {
            var sorted = schemas.OrderBy(static entry => entry.Key, StringComparer.Ordinal).ToArray();
            schemas.Clear();
            foreach (var (name, schema) in sorted)
            {
                schemas[name] = schema;
            }
        }
    }

    private static void SortOperations(IDictionary<HttpMethod, OpenApiOperation> operations)
    {
        var ordered = operations.OrderBy(static entry => entry.Key.Method, StringComparer.Ordinal).ToArray();
        operations.Clear();
        foreach (var (method, operation) in ordered)
        {
            operations[method] = operation;
        }
    }
}
