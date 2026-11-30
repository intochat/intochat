using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.Aspire;
using IntoChat.Aspire.Candidates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.AppHost.Tests.Unit;

// One fact sets INTOCHAT_PRESENCE_TOKEN process-wide, which DevicesHostingExtensions.ResolvePresenceToken falls back to, so
// this class runs alone rather than beside the hosting facts that resolve a token.
[CollectionDefinition(nameof(ChildEnvironmentHostingFacts), DisableParallelization = true)]
public sealed class ChildEnvironmentHostingCollection;

[Collection(nameof(ChildEnvironmentHostingFacts))]
public sealed class ChildEnvironmentHostingFacts
{
    private const string PresenceTokenEnvVar = "INTOCHAT_PRESENCE_TOKEN";

    [Fact]
    public async Task SystemProcessRunner_ScrubsAmbientMasterKeyAndPresenceTokenFromChildProcess()
    {
        var previousMasterKey = Environment.GetEnvironmentVariable(IntoChatOSNames.MasterKeyEnvironmentVariable);
        var previousPresence = Environment.GetEnvironmentVariable(PresenceTokenEnvVar);
        var tempDir = Directory.CreateTempSubdirectory("intochat-p05-runner-");
        try
        {
            Environment.SetEnvironmentVariable(IntoChatOSNames.MasterKeyEnvironmentVariable, "leaked-host-master-key");
            Environment.SetEnvironmentVariable(PresenceTokenEnvVar, "leaked-host-presence-token");

            var runner = new SystemProcessRunner();
            var file = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
            string[] args = OperatingSystem.IsWindows()
                ? ["/d", "/c", $"echo MK=%{IntoChatOSNames.MasterKeyEnvironmentVariable}% PR=%{PresenceTokenEnvVar}% SAFE=%CANDIDATE_SAFE%"]
                : ["-c", $"printf 'MK=%s PR=%s SAFE=%s' \"${IntoChatOSNames.MasterKeyEnvironmentVariable}\" \"${PresenceTokenEnvVar}\" \"$CANDIDATE_SAFE\""];

            var result = await runner.RunAsync(
                file,
                args,
                tempDir.FullName,
                new Dictionary<string, string> { ["CANDIDATE_SAFE"] = "ok" },
                TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.DoesNotContain("leaked-host-master-key", result.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("leaked-host-presence-token", result.Output, StringComparison.Ordinal);
            Assert.Contains("SAFE=ok", result.Output, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(IntoChatOSNames.MasterKeyEnvironmentVariable, previousMasterKey);
            Environment.SetEnvironmentVariable(PresenceTokenEnvVar, previousPresence);
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CandidateWorkspace_ScrubsLiveMasterKeyAndPresenceTokenFromCopiedHostConfiguration()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.MasterKeyConfigurationKey] = "host-master-secret",
                [PresenceProof.TokenHashConfigurationKey] = "host-presence-hash",
                [PresenceTokenEnvVar] = "host-presence-secret",
                ["IntoChatOS:Home"] = "/live/home",
            })
            .Build();

        var copiedEnv = CandidateWorkspace.CopySafeHostConfiguration(config, rewriteLoopbackForContainer: true);
        Assert.False(copiedEnv.ContainsKey(IntoChatOSNames.MasterKeyEnvironmentVariable));
        Assert.False(copiedEnv.ContainsKey(PresenceTokenEnvVar));
        Assert.False(copiedEnv.ContainsKey(PresenceProof.TokenHashEnvironmentVariable));
    }

    [Fact]
    public async Task ShellHostingExtensions_WindowAndWeb_MintPresenceProofPassHashToKernelAndProofToShell()
    {
        var tempRoot = Directory.CreateTempSubdirectory("intochat-p06-shellhost-");
        try
        {
            var windowDir = Path.Combine(tempRoot.FullName, "shell-window");
            Directory.CreateDirectory(Path.Combine(windowDir, "lib"));
            Directory.CreateDirectory(Path.Combine(windowDir, "windows"));
            Directory.CreateDirectory(Path.Combine(windowDir, "linux"));
            Directory.CreateDirectory(Path.Combine(windowDir, "macos"));
            File.WriteAllText(Path.Combine(windowDir, "pubspec.yaml"), "name: test_window_shell\n");
            File.WriteAllText(Path.Combine(windowDir, "lib", "main.dart"), "void main() {}");

            var webDir = Path.Combine(tempRoot.FullName, "shell-web");
            Directory.CreateDirectory(Path.Combine(webDir, "lib"));
            Directory.CreateDirectory(Path.Combine(webDir, "web"));
            File.WriteAllText(Path.Combine(webDir, "pubspec.yaml"), "name: test_web_shell\n");
            File.WriteAllText(Path.Combine(webDir, "lib", "main.dart"), "void main() {}");
            File.WriteAllText(Path.Combine(webDir, "web", "index.html"), "<html></html>");
            File.WriteAllText(Path.Combine(webDir, "Dockerfile"), "FROM scratch\n");

            // Window mode check
            {
                var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
                var brain = builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions())
                    .WithHosting<FlutterModuleHosting, FlutterModuleOptions>(o =>
                    {
                        o.RunDesktopApp();
                        o.Hosting = o.Hosting with { WorkingDirectory = windowDir };
                    });

                var silo = builder.AddExecutable("OperatingSystem-a", "unused", ".")
                    .WithHttpEndpoint(name: ShellNames.HttpEndpointName, targetPort: 5080)
                    .WithReference(brain);

                var siloEnv = new Dictionary<string, object>();
                var siloCtx = new EnvironmentCallbackContext(builder.ExecutionContext, silo.Resource, siloEnv, TestContext.Current.CancellationToken);
                foreach (var cb in silo.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(siloCtx); }

                Assert.False(siloEnv.ContainsKey(PresenceTokenEnvVar));
                Assert.True(siloEnv.TryGetValue(PresenceProof.TokenHashEnvironmentVariable, out var hashObj));
                var expectedHash = Assert.IsType<string>(hashObj);

                var shellResource = Assert.Single(builder.Resources.OfType<ExecutableResource>(), r => r.Name == ShellNames.DesktopResourceName);
                var shellArgs = new List<object>();
                var argsCtx = new CommandLineArgsCallbackContext(shellArgs, shellResource, TestContext.Current.CancellationToken);
                foreach (var cb in shellResource.Annotations.OfType<CommandLineArgsCallbackAnnotation>()) { await cb.Callback(argsCtx); }

                // The token reaches flutter through a defines file; the arguments (which DCP echoes into the console log)
                // name only the file.
                var definesArg = Assert.Single(shellArgs.OfType<string>(), a => a.StartsWith(ShellHostingExtensions.PresenceDefinesArgPrefix, StringComparison.Ordinal));
                var definesPath = definesArg[ShellHostingExtensions.PresenceDefinesArgPrefix.Length..];
                using (var defines = System.Text.Json.JsonDocument.Parse(File.ReadAllText(definesPath)))
                {
                    var shellToken = defines.RootElement.GetProperty(ShellHostingExtensions.PresenceDefineName).GetString()!;
                    Assert.Equal(expectedHash, PresenceProof.ComputeTokenHash(shellToken));

                    await AssertTokenStaysOutOfTheResourceModel(builder, shellToken);
                }
                if (!OperatingSystem.IsWindows())
                {
                    Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(definesPath));
                }

                var shellEnv = new Dictionary<string, object> { [IntoChatOSNames.MasterKeyEnvironmentVariable] = "ambient-mk", [PresenceTokenEnvVar] = "ambient-pt" };
                var shellCtx = new EnvironmentCallbackContext(builder.ExecutionContext, shellResource, shellEnv, TestContext.Current.CancellationToken);
                foreach (var cb in shellResource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(shellCtx); }
                Assert.False(shellEnv.ContainsKey(IntoChatOSNames.MasterKeyEnvironmentVariable));
                Assert.False(shellEnv.ContainsKey(PresenceTokenEnvVar));
            }

            // Web mode check
            {
                var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
                var brain = builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions())
                    .WithHosting<FlutterModuleHosting, FlutterModuleOptions>(o =>
                    {
                        o.RunWebApp();
                        o.Hosting = o.Hosting with { WorkingDirectory = webDir };
                    });

                var silo = builder.AddExecutable("OperatingSystem-a", "unused", ".")
                    .WithHttpEndpoint(name: ShellNames.HttpEndpointName, targetPort: 5080)
                    .WithReference(brain);

                var siloEnv = new Dictionary<string, object>();
                var siloCtx = new EnvironmentCallbackContext(builder.ExecutionContext, silo.Resource, siloEnv, TestContext.Current.CancellationToken);
                foreach (var cb in silo.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(siloCtx); }

                Assert.True(siloEnv.TryGetValue(PresenceProof.TokenHashEnvironmentVariable, out var hashObj));
                var expectedHash = Assert.IsType<string>(hashObj);

                var shellResource = Assert.Single(builder.Resources, r => r.Name == ShellNames.WebResourceName);
                var browser = Assert.Single(shellResource.Annotations.OfType<BrainBrowserAnnotation>());
                var fragmentIndex = browser.Path.IndexOf("#presence=", StringComparison.Ordinal);
                Assert.True(fragmentIndex > 0, $"Expected #presence= fragment in browser path '{browser.Path}'.");
                var fragmentToken = browser.Path[(fragmentIndex + "#presence=".Length)..];
                Assert.Equal(expectedHash, PresenceProof.ComputeTokenHash(fragmentToken));
                await AssertTokenStaysOutOfTheResourceModel(builder, fragmentToken);
            }

            // WebContainer mode check
            {
                var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
                var brain = builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions())
                    .WithHosting<FlutterModuleHosting, FlutterModuleOptions>(o =>
                    {
                        o.RunWebApp();
                        o.Hosting = o.Hosting with { WorkingDirectory = webDir, WebContainer = true };
                    });

                var shellContainer = Assert.Single(builder.Resources.OfType<ContainerResource>(), r => r.Name == ShellNames.WebResourceName);
                try
                {
                    var silo = builder.AddExecutable("OperatingSystem-a", "unused", ".")
                        .WithHttpEndpoint(name: ShellNames.HttpEndpointName, targetPort: 5080)
                        .WithReference(brain);

                    var siloEnv = new Dictionary<string, object>();
                    var siloCtx = new EnvironmentCallbackContext(builder.ExecutionContext, silo.Resource, siloEnv, TestContext.Current.CancellationToken);
                    foreach (var cb in silo.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(siloCtx); }

                    Assert.True(siloEnv.TryGetValue(PresenceProof.TokenHashEnvironmentVariable, out var hashObj));
                    var expectedHash = Assert.IsType<string>(hashObj);

                    var browser = Assert.Single(shellContainer.Annotations.OfType<BrainBrowserAnnotation>());
                    var fragmentIndex = browser.Path.IndexOf("#presence=", StringComparison.Ordinal);
                    Assert.True(fragmentIndex > 0, $"Expected #presence= fragment in container browser path '{browser.Path}'.");
                    var fragmentToken = browser.Path[(fragmentIndex + "#presence=".Length)..];
                    Assert.Equal(expectedHash, PresenceProof.ComputeTokenHash(fragmentToken));
                    await AssertTokenStaysOutOfTheResourceModel(builder, fragmentToken);

                    var containerEnv = new Dictionary<string, object> { [IntoChatOSNames.MasterKeyEnvironmentVariable] = "ambient-mk", [PresenceTokenEnvVar] = "ambient-pt" };
                    var containerCtx = new EnvironmentCallbackContext(builder.ExecutionContext, shellContainer, containerEnv, TestContext.Current.CancellationToken);
                    foreach (var cb in shellContainer.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(containerCtx); }
                    Assert.False(containerEnv.ContainsKey(IntoChatOSNames.MasterKeyEnvironmentVariable));
                    Assert.False(containerEnv.ContainsKey(PresenceTokenEnvVar));
                }
                finally
                {
                    foreach (var mount in shellContainer.Annotations.OfType<ContainerMountAnnotation>())
                    {
                        if (!string.IsNullOrWhiteSpace(mount.Source) && Path.GetDirectoryName(mount.Source) is { } mountDir)
                        {
                            DigitalBrain.Testing.TempDirectory.DeleteIfPresent(mountDir);
                        }
                    }
                }
            }
        }
        finally
        {
            DigitalBrain.Testing.TempDirectory.DeleteIfPresent(tempRoot.FullName);
        }
    }

    // Beside the desktop host, the explicit-start flutter-web target once had no endpoint, no config.json and no CORS
    // origin: the bundle probed its own origin for the kernel and showed "Unable to connect to your account".
    [Fact]
    public async Task DesktopHost_ExplicitWebTarget_ServesKernelUrlAndIsAdmittedByKernelCors()
    {
        var packageDir = Directory.CreateTempSubdirectory("intochat-web-target-");
        try
        {
            Directory.CreateDirectory(Path.Combine(packageDir.FullName, "lib"));
            Directory.CreateDirectory(Path.Combine(packageDir.FullName, "windows"));
            Directory.CreateDirectory(Path.Combine(packageDir.FullName, "linux"));
            Directory.CreateDirectory(Path.Combine(packageDir.FullName, "macos"));
            Directory.CreateDirectory(Path.Combine(packageDir.FullName, "web"));
            File.WriteAllText(Path.Combine(packageDir.FullName, "pubspec.yaml"), "name: test_shell\n");
            File.WriteAllText(Path.Combine(packageDir.FullName, "lib", "main.dart"), "void main() {}");
            File.WriteAllText(Path.Combine(packageDir.FullName, "web", "index.html"), "<html></html>");
            var ct = TestContext.Current.CancellationToken;

            var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
            var brain = builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions())
                .WithHosting<FlutterModuleHosting, FlutterModuleOptions>(o =>
                {
                    o.RunDesktopApp();
                    o.Hosting = o.Hosting with { WorkingDirectory = packageDir.FullName };
                });
            var silo = builder.AddExecutable("OperatingSystem-a", "unused", ".")
                .WithHttpEndpoint(name: ShellNames.HttpEndpointName, targetPort: 5080)
                .WithReference(brain);

            var web = Assert.Single(builder.Resources.OfType<ExecutableResource>(), r => r.Name == ShellNames.WebResourceName);
            var webEndpoint = Assert.Single(web.Annotations.OfType<EndpointAnnotation>(), e => e.Name == ShellNames.HttpEndpointName);
            Assert.False(webEndpoint.IsProxied);

            var siloEnv = new Dictionary<string, object>();
            var siloCtx = new EnvironmentCallbackContext(builder.ExecutionContext, silo.Resource, siloEnv, ct);
            foreach (var cb in silo.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(siloCtx); }
            // The kernel admits the web target's origin: the one variable the silo receives that names its endpoint.
            var origin = Assert.Single(siloEnv, e => e.Value is EndpointReference reference && ReferenceEquals(reference.Resource, web));
            Assert.EndsWith(nameof(IntoChat.OS.Host.Http.KernelCorsOptions.AllowedOrigin), origin.Key, StringComparison.Ordinal);

            var siloEndpoint = Assert.Single(silo.Resource.Annotations.OfType<EndpointAnnotation>(), e => e.Name == ShellNames.HttpEndpointName);
            siloEndpoint.AllocatedEndpoint = new AllocatedEndpoint(siloEndpoint, "localhost", 5080);
            webEndpoint.AllocatedEndpoint = new AllocatedEndpoint(webEndpoint, "127.0.0.1", 54999);

            var args = new List<object>();
            var argsCtx = new CommandLineArgsCallbackContext(args, web, ct);
            foreach (var cb in web.Annotations.OfType<CommandLineArgsCallbackAnnotation>()) { await cb.Callback(argsCtx); }
            // The served port is the endpoint's own target port, so the endpoint names the address flutter binds.
            var rendered = args.Select(static a => a is IManifestExpressionProvider expression ? expression.ValueExpression : a as string).ToList();
            Assert.Contains("--web-hostname=" + ShellNames.FlutterWebHostname, rendered);
            Assert.Contains($"--web-port={{{ShellNames.WebResourceName}.bindings.{ShellNames.HttpEndpointName}.targetPort}}", rendered);
            // #834: a web build compiles its defines into main.dart.js, served to any local reader of the port, so the
            // presence token never goes into it. The person signs in through the kernel, as on any browser.
            Assert.DoesNotContain(rendered, a => a?.StartsWith(ShellHostingExtensions.PresenceDefinesArgPrefix, StringComparison.Ordinal) == true);

            using var services = new ServiceCollection().BuildServiceProvider();
            await builder.Eventing.PublishAsync(new BeforeResourceStartedEvent(web, services), ct);
            using var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(packageDir.FullName, "web", "config.json")));
            Assert.Equal("http://localhost:5080", config.RootElement.GetProperty(ShellNames.UIBaseEnvironmentVariable).GetString());
        }
        finally
        {
            DigitalBrain.Testing.TempDirectory.DeleteIfPresent(packageDir.FullName);
        }
    }

    // #661 put the presence token into the kernel's DevUI and Orleans Dashboard links. Every URL annotation of every resource is
    // credential-free; the sign-in runs through the kernel's dashboard-only commands, which mint a single-use ticket per click.
    [Fact]
    public async Task KernelPageLinksCarryNoCredentialAndSignInThroughDashboardOnlyCommands()
    {
        const string token = "Configured-Presence_Token-For-Facts-0123456789abcd";
        var os = IntoChat.OS.Aspire.Hosting.Tests.Unit.AppHostChainFacts.Compose("local", (PresenceProof.ConfigurationKey, token));
        var builder = os.ApplicationBuilder;
        var ct = TestContext.Current.CancellationToken;

        var urls = new List<string>();
        foreach (var resource in builder.Resources)
        {
            var seeded = resource is IResourceWithEndpoints withEndpoints
                ? resource.Annotations.OfType<EndpointAnnotation>()
                    .Select(e => new ResourceUrlAnnotation { Url = "http://localhost:1/", Endpoint = new EndpointReference(withEndpoints, e) })
                    .ToList()
                : [];
            var context = new ResourceUrlsCallbackContext(builder.ExecutionContext, resource, seeded, ct);
            foreach (var cb in resource.Annotations.OfType<ResourceUrlsCallbackAnnotation>()) { await cb.Callback(context); }
            urls.AddRange(context.Urls.Select(static u => u.Url));
            urls.AddRange(resource.Annotations.OfType<ResourceUrlAnnotation>().Select(static u => u.Url));
        }
        Assert.Contains(urls, static u => u.EndsWith("/devui/", StringComparison.Ordinal));
        Assert.Contains(urls, static u => u.EndsWith("/orleans/", StringComparison.Ordinal));
        foreach (var url in urls)
        {
            Assert.DoesNotContain("presence=", url, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(token, url, StringComparison.Ordinal);
        }

        var kernels = builder.Resources.Where(static r => r.Annotations.OfType<ResourceCommandAnnotation>().Any(static c => c.Name == "open-devui")).ToArray();
        Assert.NotEmpty(kernels);
        foreach (var kernel in kernels)
        {
            foreach (var (name, _, _) in KernelPageCommands.Pages)
            {
                var command = Assert.Single(kernel.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == name);
                Assert.Equal(ResourceCommandVisibility.UI, command.Visibility);
            }
        }
        // Environment callbacks on the composed OS resolve services, so they run against the built application.
        await using var app = builder.Build();
        await AssertTokenStaysOutOfTheResourceModel(builder, token,
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DistributedApplicationExecutionContext>(app.Services));
    }

    // Every presence token the AppHost can reach is masked by the Aspire bridge: the shell's minted token, the configured one,
    // the token file and the environment variable. (This class runs alone: the fact sets the variable process-wide.)
    [Fact]
    public async Task TheAspireBridgeMasksEveryPresenceTokenSource()
    {
        const string configured = "Configured-Presence_Token-For-Facts-0123456789abcd";
        const string fromFile = "File-Presence_Token-For-Facts-0123456789abcdefghij";
        const string fromEnv = "Env-Presence_Token-For-Facts-0123456789abcdefghijk";
        var tokenFile = Path.Combine(Directory.CreateTempSubdirectory("intochat-presence-file-").FullName, "presence");
        File.WriteAllText(tokenFile, fromFile);
        var previous = Environment.GetEnvironmentVariable(PresenceTokenEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(PresenceTokenEnvVar, fromEnv);
            var os = IntoChat.OS.Aspire.Hosting.Tests.Unit.AppHostChainFacts.Compose("local",
                ("IntoChatOS:Shell:Enabled", "true"),
                (PresenceProof.ConfigurationKey, configured),
                (PresenceProof.TokenFileConfigurationKey, tokenFile));
            var shellToken = ShellHostingExtensions.TryGetPresenceToken(os);
            Assert.False(string.IsNullOrEmpty(shellToken));

            await using var app = os.ApplicationBuilder.Build();
            var secrets = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetRequiredService<IntoChat.Aspire.Hosting.AspireBridgeSecrets>(app.Services);
            secrets.Resolve();
            foreach (var token in new[] { shellToken!, configured, fromFile, fromEnv })
            {
                Assert.Equal($"token {AspireRedaction.Redacted} end", secrets.Mask($"token {token} end"));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(PresenceTokenEnvVar, previous);
            DigitalBrain.Testing.TempDirectory.DeleteIfPresent(Path.GetDirectoryName(tokenFile)!);
        }
    }

    // What Aspire publishes about a resource (dashboard, resource snapshots, Aspire MCP, DCP's start line) comes from its
    // arguments, environment and URL annotations. None of them, on any resource, may carry the presence token. The only
    // annotation allowed to hold it is BrainBrowserAnnotation, which is ours and which Aspire never publishes.
    private static async Task AssertTokenStaysOutOfTheResourceModel(IDistributedApplicationBuilder builder, string token,
        DistributedApplicationExecutionContext? execution = null)
    {
        execution ??= builder.ExecutionContext;
        var ct = TestContext.Current.CancellationToken;
        foreach (var resource in builder.Resources)
        {
            var args = new List<object>();
            var argsCtx = new CommandLineArgsCallbackContext(args, resource, ct) { ExecutionContext = execution };
            foreach (var cb in resource.Annotations.OfType<CommandLineArgsCallbackAnnotation>()) { await cb.Callback(argsCtx); }
            if (resource is ExecutableResource executable) { args.Add(executable.Command); }

            var env = new Dictionary<string, object>();
            var envCtx = new EnvironmentCallbackContext(execution, resource, env, ct);
            foreach (var cb in resource.Annotations.OfType<EnvironmentCallbackAnnotation>()) { await cb.Callback(envCtx); }

            var published = args.Select(static a => a.ToString() ?? "")
                .Concat(env.Select(static e => $"{e.Key}={e.Value}"))
                .Concat(resource.Annotations.OfType<ResourceUrlAnnotation>().Select(static u => u.Url));
            foreach (var value in published)
            {
                Assert.False(value.Contains(token, StringComparison.Ordinal), $"Resource '{resource.Name}' publishes the presence token in '{value}'.");
                Assert.DoesNotContain(ShellHostingExtensions.PresenceDefineName + "=", value, StringComparison.Ordinal);
            }

            foreach (var annotation in resource.Annotations.Where(static a => a is not BrainBrowserAnnotation))
            {
                foreach (var property in annotation.GetType().GetProperties().Where(static p => p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0))
                {
                    var value = property.GetValue(annotation) as string ?? "";
                    Assert.False(value.Contains(token, StringComparison.Ordinal),
                        $"Resource '{resource.Name}' carries the presence token in {annotation.GetType().Name}.{property.Name}.");
                }
            }
        }
    }

    [Fact]
    public async Task SandboxModuleHosting_WiresSandboxKernelUrlToKernelHttpEndpoint()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var brain = builder.AddIntoChatOSBrain("modules", new IntoChatOSHostingOptions())
            .WithHosting<SandboxModuleHosting>();

        var silo = builder.AddExecutable("OperatingSystem-a", "unused", ".")
            .WithHttpEndpoint(name: "http", targetPort: 5080)
            .WithReference(brain);

        var sandbox = Assert.Single(builder.Resources.OfType<ContainerResource>(), r => r.Name == SandboxModuleHosting.ResourceName);
        var sandboxEnv = new Dictionary<string, object>();
        var sandboxCtx = new EnvironmentCallbackContext(builder.ExecutionContext, sandbox, sandboxEnv, TestContext.Current.CancellationToken);
        foreach (var cb in sandbox.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await cb.Callback(sandboxCtx);
        }

        Assert.True(sandboxEnv.TryGetValue("SANDBOX_KERNEL_URL", out var kernelUrl));
        var endpointRef = Assert.IsType<EndpointReference>(kernelUrl);
        Assert.Same(silo.Resource, endpointRef.Resource);
        Assert.Equal("http", endpointRef.EndpointName);
        Assert.False(sandboxEnv.ContainsKey("KERNEL_URL"));
        Assert.True(sandboxEnv.TryGetValue("SANDBOX_ENROLL_KEY", out var enrollKey));
        Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(enrollKey)));
    }

    [Fact]
    public void SandboxModuleHosting_IsolatesContainerPublishArtifactsPath()
    {
        var repoRoot = Path.Combine(Path.GetTempPath(), "intochat-repo-root");
        var projectPath = Path.Combine(repoRoot, "sandbox", "IntoChat.OS.Sandbox.csproj");

        var request = SandboxModuleHosting.CreatePublishRequest(repoRoot, projectPath);

        Assert.Equal("dotnet", request.FileName);
        Assert.Equal(repoRoot, request.WorkingDirectory);
        Assert.Contains("publish", request.Arguments!);
        Assert.Contains("/t:PublishContainer", request.Arguments!);
        Assert.Contains($"-p:ArtifactsPath={Path.Combine(repoRoot, "artifacts", "sandbox-container")}", request.Arguments!);
    }
}
