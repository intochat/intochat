using IntoChat.OS.Host.Configuration;
#if INTOCHAT_OS_OPENAPI
using Grpc.AspNetCore.Server;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.OpenApi;
#endif

namespace IntoChat.OS.Kernel.Http;

// The committed HTTP contract, openapi/openapi.json. dotnet-getdocument (Microsoft.Extensions.ApiDescription.Server) boots the
// kernel with a no-op server at build time and writes the document; eng/openapi.cs diffs it against the committed copy.
// The document is registered only inside that build-time run: a running OS serves no OpenAPI endpoint, and the Native AOT image
// (IntoChatOSAot) does not reference the OpenAPI packages at all.
public static class OpenApiContract
{
    public const string DocumentName = "v1";

    // The tag of a routed endpoint ApiExplorer cannot describe (a RequestDelegate handler, a health check, MCP): path and method only.
    public const string UntypedTag = "Untyped";

    // Whether this process is the build-time document generator rather than a running OS.
    public static bool IsGenerating { get; } = string.Equals(
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name,
        "GetDocument.Insider",
        StringComparison.OrdinalIgnoreCase);

    // A self-contained, deterministic boot for the generator: the local topology in a throwaway home with a zero master key, no
    // shell, no front and no developer UI (its /devui, /brain, /runs and OpenAI-compatible routes are not part of the contract).
    // The container-backed modules the local topology leaves off map no HTTP routes.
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
            [IntoChatOSNames.ConfiguredCustodyAcknowledgedConfigurationKey] = "true",
            ["OrleansDashboard:Enabled"] = "false",
            [DevUI.DevUIHosting.EnabledKey] = "false",
        });
    }

    public static IServiceCollection AddOpenApiContract(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
#if INTOCHAT_OS_OPENAPI
        services.AddOpenApi(DocumentName, options => options.AddDocumentTransformer((document, context, _) =>
        {
            document.Info.Title = "IntoChat OS API";
            document.Info.Version = DocumentName;
            document.Servers = [new OpenApiServer { Url = "http://localhost:5310", Description = "A local IntoChat OS kernel" }];
            AddUntypedRoutes(document, context.ApplicationServices.GetRequiredService<EndpointDataSource>());
            Sort(document);
            return Task.CompletedTask;
        }));
#endif
        return services;
    }

#if INTOCHAT_OS_OPENAPI
    // Every routed endpoint ApiExplorer left out, by path and method, so the contract names each HTTP route the kernel answers.
    // gRPC (Platform/neurons.proto is its contract), fallbacks and endpoints excluded from description stay out.
    private static void AddUntypedRoutes(OpenApiDocument document, EndpointDataSource endpoints)
    {
        document.Paths ??= [];
        var added = false;
        foreach (var endpoint in endpoints.Endpoints.OfType<RouteEndpoint>())
        {
            var metadata = endpoint.Metadata;
            if (metadata.GetMetadata<IExcludeFromDescriptionMetadata>() is { ExcludeFromDescription: true }
                || metadata.GetMetadata<GrpcMethodMetadata>() is not null
                || endpoint.Order == int.MaxValue
                || endpoint.RoutePattern.RawText is not { } raw
                || raw.Contains("grpcunimplemented", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var path = PathOf(endpoint.RoutePattern);
            var methods = metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } declared ? declared : [HttpMethods.Get];
            if (!document.Paths.TryGetValue(path, out var existing))
            {
                existing = new OpenApiPathItem();
                document.Paths[path] = existing;
            }

            if (existing is not OpenApiPathItem item) { continue; }
            foreach (var method in methods)
            {
                var verb = HttpMethod.Parse(method);
                if (item.Operations?.ContainsKey(verb) == true) { continue; }
                item.AddOperation(verb, new OpenApiOperation
                {
                    Tags = new HashSet<OpenApiTagReference> { new(UntypedTag, document) },
                    Parameters = [.. endpoint.RoutePattern.Parameters.Select(static parameter => (IOpenApiParameter)new OpenApiParameter
                    {
                        Name = parameter.Name,
                        In = ParameterLocation.Path,
                        Required = true,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    })],
                    Responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Description = "OK" } },
                });
                added = true;
            }
        }

        if (added)
        {
            document.Tags ??= new HashSet<OpenApiTag>();
            if (!document.Tags.Any(static tag => tag.Name == UntypedTag)) { document.Tags.Add(new OpenApiTag { Name = UntypedTag }); }
        }
    }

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

    // Paths, the operations of each path and the component schemas in ordinal order, so the committed diff is stable.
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
                    var ordered = operations.OrderBy(static entry => entry.Key.Method, StringComparer.Ordinal).ToArray();
                    operations.Clear();
                    foreach (var (method, operation) in ordered) { operations[method] = operation; }
                }
            }
        }

        if (document.Components?.Schemas is { } schemas)
        {
            var sorted = schemas.OrderBy(static entry => entry.Key, StringComparer.Ordinal).ToArray();
            schemas.Clear();
            foreach (var (name, schema) in sorted) { schemas[name] = schema; }
        }
    }
#endif
}
