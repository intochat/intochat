using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Boot.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal static class ShellServedConfig
{
    public const string ContainerPath = "/usr/share/nginx/html/config.json";

    public static string Payload(string uiBase, string shell, string chat)
        => JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [ShellNames.UIBaseEnvironmentVariable] = uiBase,
            [ShellNames.ShellEnvironmentVariable] = shell,
            [ShellNames.ChatEnvironmentVariable] = chat,
        });
}

internal sealed partial class ShellTempDirectoryRegistry(
    ILogger<ShellTempDirectoryRegistry> logger,
    IHostApplicationLifetime lifetime) : IDistributedApplicationEventingSubscriber
{
    private readonly ConcurrentBag<string> _directories = [];
    private int _registered;

    public void Track(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directories.Add(directory);
    }

    public Task SubscribeAsync(IDistributedApplicationEventing eventing, DistributedApplicationExecutionContext executionContext, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            lifetime.ApplicationStopped.Register(CleanupAll);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => CleanupAll();
        }

        return Task.CompletedTask;
    }

    private void CleanupAll()
    {
        foreach (var directory in _directories)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Warn_cleaning_up_a_temporary_shell_direct(logger, error);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "cleaning up a temporary shell directory")]
    private static partial void Warn_cleaning_up_a_temporary_shell_direct(ILogger logger, Exception exception);
}

internal sealed class FlutterWebBuildHealthCheck(
    Func<CancellationToken, IAsyncEnumerable<string>> readLines,
    Func<CancellationToken, Task<bool>>? bundleServed = null) : IHealthCheck
{
    public FlutterWebBuildHealthCheck(
        ResourceLoggerService logs,
        IResource resource,
        EndpointReference endpoint,
        IHttpClientFactory? httpClientFactory = null)
        : this(ct => ReadLines(logs, resource, ct), ct => BundleServedAsync(endpoint, logs.GetLogger(resource), httpClientFactory, ct))
    {
    }

    private static async IAsyncEnumerable<string> ReadLines(ResourceLoggerService logs, IResource resource, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var batch in logs.GetAllAsync(resource).WithCancellation(ct))
        {
            foreach (var line in batch)
            {
                yield return line.Content;
            }
        }
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var ready = false;
        async Task ReadAsync()
        {
            await foreach (var line in readLines(cancellationToken).WithCancellation(cancellationToken))
            {
                if (line.Contains("Starting process...", StringComparison.Ordinal) || line.Contains("Launching lib", StringComparison.Ordinal))
                {
                    ready = false;
                }
                else if (line.Contains(" is being served at http", StringComparison.Ordinal))
                {
                    ready = true;
                }
            }
        }

        await Task.WhenAny(ReadAsync()).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (ready || (bundleServed is not null && await bundleServed(cancellationToken).ConfigureAwait(false)))
        {
            return HealthCheckResult.Healthy();
        }

        return HealthCheckResult.Unhealthy("Waiting for the current Flutter web compilation.");
    }

    private static async Task<bool> BundleServedAsync(
        EndpointReference endpoint,
        ILogger logger,
        IHttpClientFactory? httpClientFactory,
        CancellationToken ct)
    {
        if (httpClientFactory is null)
        {
            return false;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            using var http = httpClientFactory.CreateClient();
            using var response = await http.GetAsync(new Uri(new Uri(endpoint.Url), "main.dart.js"), HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(error, "Flutter web bundle probe failed.");
            return false;
        }
    }
}

internal static class WebShellEndpointBinding
{
    public static (IResourceBuilder<ContainerResource> Container, string ServedConfigPath) CreateShellContainer(
        IDistributedApplicationBuilder appHost,
        IntoChatOSBuilder brain,
        string packageRoot,
        string resourceName,
        string presenceToken)
    {
        var shellDirectory = FlutterHostLaunch.ResolveWebPackageDirectory(packageRoot)
            ?? throw new InvalidOperationException($"Containerized web shell needs lib/main.dart and a 'web/' folder under '{packageRoot}'.");
        var dockerfile = Path.Combine(shellDirectory, "Dockerfile");
        if (!File.Exists(dockerfile))
        {
            throw new InvalidOperationException($"Containerized web shell needs a Dockerfile at '{dockerfile}'.");
        }

        var servedConfigDirectory = Directory.CreateTempSubdirectory("intochat-os-shell-").FullName;
        PresenceDefinesWriter.RegisterTempDirectoryCleanup(appHost, servedConfigDirectory);
        var servedConfigPath = Path.Combine(servedConfigDirectory, "config.json");
        File.WriteAllText(servedConfigPath, "{}");

        var container = appHost
            .AddDockerfile(resourceName, shellDirectory, Path.GetRelativePath(shellDirectory, dockerfile))
            .WithEnvironment(static context => ChildEnvironmentPolicy.ScrubObjects(context.EnvironmentVariables))
            .WithHttpEndpoint(targetPort: 80, name: ShellNames.HttpEndpointName)
            .WithHttpHealthCheck("/")
            .WithBindMount(servedConfigPath, ShellServedConfig.ContainerPath, isReadOnly: true)
            .WithParentRelationship(brain.GetOrAddModuleNode(ShellNames.ModuleId))
            .AsBrainBrowser(path: $"/?semantics=true#presence={presenceToken}", readySelector: "flt-semantics");
        return (container, servedConfigPath);
    }

    public static void ConfigureDevWebHost(
        IDistributedApplicationBuilder appHost,
        IResourceBuilder<ExecutableResource> host,
        string resourceName,
        string? deviceTarget,
        string presenceToken)
    {
        if (string.Equals(deviceTarget, ShellNames.DefaultWebDeviceTarget, StringComparison.OrdinalIgnoreCase))
        {
            appHost.Services.AddHttpClient();
            var buildCheck = resourceName + "-build";
            appHost.Services.AddHealthChecks().Add(new HealthCheckRegistration(
                buildCheck,
                services => new FlutterWebBuildHealthCheck(
                    services.GetRequiredService<ResourceLoggerService>(),
                    host.Resource,
                    host.GetEndpoint(ShellNames.HttpEndpointName),
                    services.GetService<IHttpClientFactory>()),
                failureStatus: null,
                tags: null));
            host.WithHealthCheck(buildCheck);
        }

        host.WithHttpEndpoint(name: ShellNames.HttpEndpointName, env: "INTOCHATOS_WEB_PORT", isProxied: false)
            .WithEndpoint(ShellNames.HttpEndpointName, static endpoint => endpoint.TargetHost = ShellNames.FlutterWebHostname, createIfNotExists: false)
            .WithHttpHealthCheck("/")
            .AsBrainBrowser(path: $"/?semantics=true#presence={presenceToken}", readySelector: "flt-semantics");
        host.WithArgs(ReferenceExpression.Create($"--web-port={host.GetEndpoint(ShellNames.HttpEndpointName).Property(EndpointProperty.TargetPort)}"));
    }
}
