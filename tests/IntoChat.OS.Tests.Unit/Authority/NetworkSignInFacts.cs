using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Tests.Unit.Authority;

// Sign-in on a kernel that listens beyond loopback, in every topology: it refuses to start without a sign-in module unless the
// bootstrap credential or the explicit opt-in is configured, and the built-in registration is closed there whatever is configured.
// No fact opens a socket: the host runs on a server that binds nothing, so a network address is only ever configuration here.
public sealed class NetworkSignInFacts
{
    private const string Network = "http://0.0.0.0:8080";
    private const string Loopback = "http://127.0.0.1:8080";
    private const string UsernameKey = "IntoChatOS:Auth:Username";
    private const string PasswordKey = "IntoChatOS:Auth:Password";
    private const string AllowKey = "IntoChatOS:Auth:AllowOpenOnNetwork";
    private const string Secret = "bootstrap-password-must-not-leak";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Empty stands for an unset topology, which means local.
    public static TheoryData<string> Topologies => new() { "", "local", "local+cloud", "cloud" };

    [Fact]
    public async Task NetworkAndLoopbackSignInRulesHoldAcrossEveryTopologyAndBinding()
    {
        await NetworkAndLoopbackRulesHoldAcrossEveryTopology();
        await AContainerIsNotExempt();
        await WithNoListenerConfigured_NothingChanges();
        await TheCloudComposition_StartsAndServesAsBefore(Network);
        await TheCloudComposition_StartsAndServesAsBefore(Loopback);
        await TheOptionAlone_IsNotASignInModule();
        await AListenerBoundInCodeBeyondLoopback_StopsTheKernel_WhenTheRuleIsNotMet();
        await AListenerBoundInCodeBeyondLoopback_StopsTheKernel_WhileRegistrationIsMapped();
        await AListenerBoundInCodeBeyondLoopback_IsFine_UnderASignInModule();
        ExposureDetectionSeparatesBeyondLoopbackFromLoopbackOnly();
        TheDecision_IsOneTable();
    }

    private static async Task NetworkAndLoopbackRulesHoldAcrossEveryTopology()
    {
        foreach (var row in Topologies)
        {
            var topology = row.Data;
            await using (var bare = TestKernel.Build(Settings(topology, Network)))
            {
                var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => bare.App.StartAsync(Ct));
                Assert.Contains(Network, refusal.Message, StringComparison.Ordinal);
                Assert.False(bare.Server.Started);
            }

            var credSettings = Settings(topology, Network);
            credSettings[UsernameKey] = "operator";
            credSettings[PasswordKey] = Secret;
            await using (var withCred = TestKernel.Build(credSettings))
            {
                await withCred.App.StartAsync(Ct);
                Assert.False(withCred.Exit.Failed);
                Assert.DoesNotContain("/identity/register", withCred.Routes());
                Assert.Contains("/identity/login", withCred.Routes());
                Assert.Equal(StatusCodes.Status401Unauthorized, await withCred.Server.Send("POST", "/identity/register"));
            }

            var optInSettings = Settings(topology, Network);
            optInSettings[AllowKey] = "true";
            await using (var withOptIn = TestKernel.Build(optInSettings))
            {
                await withOptIn.App.StartAsync(Ct);
                Assert.False(withOptIn.Exit.Failed);
                Assert.DoesNotContain("/identity/register", withOptIn.Routes());
                Assert.Equal(StatusCodes.Status401Unauthorized, await withOptIn.Server.Send("POST", "/identity/register"));
            }

            await using (var loopback = TestKernel.Build(Settings(topology, Loopback)))
            {
                await loopback.App.StartAsync(Ct);
                Assert.False(loopback.Exit.Failed);
                Assert.Contains("/identity/register", loopback.Routes());
                Assert.Contains("/identity/login", loopback.Routes());
                Assert.NotEqual(StatusCodes.Status401Unauthorized, await loopback.Server.Send("POST", "/identity/register"));
            }

            await using var withModule = TestKernel.Build(Settings(topology, Network), SignInModule);
            await withModule.App.StartAsync(Ct);
            Assert.False(withModule.Exit.Failed);
            Assert.DoesNotContain("/identity/register", withModule.Routes());
            Assert.DoesNotContain("/identity/login", withModule.Routes());
        }
    }

    private static async Task AContainerIsNotExempt()
    {
        var settings = Settings("local", Network);
        settings["DOTNET" + "_RUNNING_IN_CONTAINER"] = "true";
        await using var kernel = TestKernel.Build(settings);

        await Assert.ThrowsAsync<InvalidOperationException>(() => kernel.App.StartAsync(Ct));
    }

    private static async Task WithNoListenerConfigured_NothingChanges()
    {
        await using var kernel = TestKernel.Build(Settings(null, urls: null));

        await kernel.App.StartAsync(Ct);

        Assert.False(kernel.Exit.Failed);
        Assert.Contains("/identity/register", kernel.Routes());
    }

    // A sign-in module composition under the cloud topology starts and keeps built-in password endpoints closed.
    private static async Task TheCloudComposition_StartsAndServesAsBefore(string urls)
    {
        await using var kernel = TestKernel.Build(Settings("cloud", urls), SignInModule);

        await kernel.App.StartAsync(Ct);

        Assert.False(kernel.Exit.Failed);
        Assert.DoesNotContain("/identity/register", kernel.Routes());
        Assert.DoesNotContain("/identity/login", kernel.Routes());
        Assert.Equal(StatusCodes.Status401Unauthorized, await kernel.Server.Send("POST", "/identity/register"));
        Assert.Equal(StatusCodes.Status401Unauthorized, await kernel.Server.Send("POST", "/identity/login"));
    }

    // Switching the built-in routes off by configuration is not a sign-in module: nothing took sign-in over.
    private static async Task TheOptionAlone_IsNotASignInModule()
    {
        var settings = Settings("cloud", Network);
        settings[IdentityHostOptions.Key(nameof(IdentityHostOptions.BuiltInPasswordEndpoints))] = "false";
        await using var kernel = TestKernel.Build(settings);

        await Assert.ThrowsAsync<InvalidOperationException>(() => kernel.App.StartAsync(Ct));
    }

    // A listener set in code is invisible to configuration: the addresses the server really bound are checked after the bind.
    private static async Task AListenerBoundInCodeBeyondLoopback_StopsTheKernel_WhenTheRuleIsNotMet()
    {
        await using var kernel = TestKernel.Build(Settings("cloud", Loopback), boundInCode: [Network]);

        await kernel.App.StartAsync(Ct);

        Assert.True(kernel.Exit.Failed);
        Assert.True(kernel.App.Lifetime.ApplicationStopping.IsCancellationRequested);
    }

    private static async Task AListenerBoundInCodeBeyondLoopback_StopsTheKernel_WhileRegistrationIsMapped()
    {
        var settings = Settings("cloud", Loopback);
        settings[UsernameKey] = "operator";
        settings[PasswordKey] = Secret;
        await using var kernel = TestKernel.Build(settings, boundInCode: [Network]);

        await kernel.App.StartAsync(Ct);

        Assert.Contains("/identity/register", kernel.Routes());
        Assert.True(kernel.Exit.Failed);
        Assert.True(kernel.App.Lifetime.ApplicationStopping.IsCancellationRequested);
    }

    private static async Task AListenerBoundInCodeBeyondLoopback_IsFine_UnderASignInModule()
    {
        await using var kernel = TestKernel.Build(Settings("cloud", Loopback), SignInModule, boundInCode: [Network]);

        await kernel.App.StartAsync(Ct);

        Assert.False(kernel.Exit.Failed);
        Assert.False(kernel.App.Lifetime.ApplicationStopping.IsCancellationRequested);
    }

    private static void ExposureDetectionSeparatesBeyondLoopbackFromLoopbackOnly()
    {
        (string Key, string Value)[] exposed =
        [
            ("urls", "http://0.0.0.0:8080"), ("urls", "http://127.0.0.1:5080;http://192.168.1.20:5080"),
            ("ASPNETCORE" + "_URLS", "http://+:8080"), ("DOTNET" + "_URLS", "http://[::]:8080"),
            ("urls", "http://brain.example.com:8080"), ("Kestrel:Endpoints:Http:Url", "http://*:8080"),
            ("ASPNETCORE" + "_HTTP_PORTS", "8080"), ("HTTPS_PORTS", "8443"), ("IntoChatOS:Bind", "0.0.0.0"),
        ];
        foreach (var (key, value) in exposed)
        {
            Assert.NotEmpty(NetworkSignIn.Exposed(Configuration(new() { [key] = value })));
        }

        (string Key, string Value)[] local =
        [
            ("urls", "http://127.0.0.1:8080"), ("urls", "http://localhost:5080;https://[::1]:5443"),
            ("Kestrel:Endpoints:Http:Url", "http://localhost:8080"), ("IntoChatOS:Bind", "127.0.0.1"),
            ("IntoChatOS:Home", "anything"),
        ];
        foreach (var (key, value) in local)
        {
            Assert.Empty(NetworkSignIn.Exposed(Configuration(new() { [key] = value })));
        }
    }

    private static void TheDecision_IsOneTable()
    {
        var bare = Configuration([]);
        var credential = Configuration(new() { [UsernameKey] = "operator", [PasswordKey] = Secret });
        var optIn = Configuration(new() { [AllowKey] = "true" });
        string[] loopback = [];
        string[] network = [Network];

        // Loopback: as it was, whatever else is configured.
        Assert.Equal(new NetworkSignIn.Verdict(true, true, null), NetworkSignIn.Decide(loopback, signInModule: false, builtInPasswordEndpoints: true, bare));
        Assert.Equal(new NetworkSignIn.Verdict(true, false, null), NetworkSignIn.Decide(loopback, signInModule: true, builtInPasswordEndpoints: false, bare));
        // Network with a sign-in module: as it was.
        Assert.Equal(new NetworkSignIn.Verdict(true, false, null), NetworkSignIn.Decide(network, signInModule: true, builtInPasswordEndpoints: false, bare));
        // Network without one: the two ways out start it, and registration is closed in each.
        Assert.Equal(new NetworkSignIn.Verdict(true, false, null), NetworkSignIn.Decide(network, signInModule: false, builtInPasswordEndpoints: true, credential));
        Assert.Equal(new NetworkSignIn.Verdict(true, false, null), NetworkSignIn.Decide(network, signInModule: false, builtInPasswordEndpoints: true, optIn));
        var refused = NetworkSignIn.Decide(network, signInModule: false, builtInPasswordEndpoints: true, bare);
        Assert.False(refused.Starts);
        Assert.False(refused.OpenRegistration);
        Assert.NotNull(refused.Refusal);
        // Half a credential is none.
        Assert.False(NetworkSignIn.Decide(network, false, true, Configuration(new() { [UsernameKey] = "operator" })).Starts);
    }

    private static Dictionary<string, string?> Settings(string? topology, string? urls)
    {
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [AuthKeys.Posture] = "Secured" };
        if (!string.IsNullOrEmpty(topology)) { settings[IntoChatOSNames.TopologyKey] = topology; }
        if (urls is not null) { settings["urls"] = urls; }
        return settings;
    }

    private static IConfiguration Configuration(Dictionary<string, string?> settings)
        => new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    // What a sign-in module leaves on the host: it takes the password routes away and binds the sessions over its own port.
    private static void SignInModule(IServiceCollection services)
    {
        services.PostConfigure<IdentityHostOptions>(identity => identity.BuiltInPasswordEndpoints = false);
        services.AddSingleton<IIdentitySessionPort, ModuleSessions>();
    }

    private sealed class TestKernel(WebApplication app, SocketlessServer server, RecordingExit exit) : IAsyncDisposable
    {
        public WebApplication App => app;
        public SocketlessServer Server => server;
        public RecordingExit Exit => exit;

        public static TestKernel Build(Dictionary<string, string?> settings, Action<IServiceCollection>? compose = null, string[]? boundInCode = null)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
                ApplicationName = typeof(NetworkSignInFacts).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            // The process environment must not decide what these hosts listen on.
            foreach (var key in (string[])["urls", "ASPNETCORE" + "_URLS", "DOTNET" + "_URLS", "ASPNETCORE" + "_HTTP_PORTS", "ASPNETCORE" + "_HTTPS_PORTS", "DOTNET" + "_HTTP_PORTS", "DOTNET" + "_HTTPS_PORTS", "HTTP_PORTS", "HTTPS_PORTS"])
            { settings.TryAdd(key, null); }
            builder.Configuration.AddInMemoryCollection(settings);
            var server = new SocketlessServer(boundInCode ?? []);
            var exit = new RecordingExit();
            builder.Services.AddSingleton<OpenPostureLoopback.OpenPostureExit>(exit);
            // The kernel registers these before the modules and the platform (AddIntoChatOSServer).
            compose?.Invoke(builder.Services);
            builder.Services.AddIdentity();
            builder.Services.AddSingleton<IServer>(server);

            var app = builder.Build();
            app.UseAuthentication();
            app.UseAccountSession();
            IdentityEndpoints.Map(app);
            return new TestKernel(app, server, exit);
        }

        public string[] Routes()
            => [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().Select(route => route.RoutePattern.RawText ?? "")];

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }

    private sealed class RecordingExit : OpenPostureLoopback.OpenPostureExit
    {
        public bool Failed { get; private set; }
        public override void Fail() => Failed = true;
    }

    // Serves the application in memory. Its address list starts with what the host bound in code, as Kestrel's does.
    private sealed class SocketlessServer : IServer
    {
        private Func<string, string, Task<int>>? _send;

        public SocketlessServer(string[] boundInCode)
        {
            var addresses = new BoundAddresses();
            foreach (var address in boundInCode) { addresses.Addresses.Add(address); }
            Features.Set<IServerAddressesFeature>(addresses);
        }

        public IFeatureCollection Features { get; } = new FeatureCollection();
        public bool Started => _send is not null;

        public Task<int> Send(string method, string path)
            => (_send ?? throw new InvalidOperationException("The server has not started."))(method, path);

        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull
        {
            _send = async (method, path) =>
            {
                var features = new FeatureCollection();
                features.Set<IHttpRequestFeature>(new HttpRequestFeature { Method = method, Path = path, Scheme = "http", Protocol = "HTTP/1.1" });
                var response = new HttpResponseFeature();
                features.Set<IHttpResponseFeature>(response);
                features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(new MemoryStream()));
                var context = application.CreateContext(features);
                try
                {
                    await application.ProcessRequestAsync(context);
                    application.DisposeContext(context, null);
                }
                catch (Exception failure)
                {
                    application.DisposeContext(context, failure);
                    throw;
                }
                return response.StatusCode;
            };
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() { }

        private sealed class BoundAddresses : IServerAddressesFeature
        {
            ICollection<string> IServerAddressesFeature.Addresses => Addresses;
            public List<string> Addresses { get; } = [];
            public bool PreferHostingUrls { get; set; }
        }
    }

    private sealed class ModuleSessions : IIdentitySessionPort
    {
        public Task<SessionIssued> Issue(SessionRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task End(string sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<Member?> Validate(string sessionId, CancellationToken cancellationToken) => Task.FromResult<Member?>(null);
        public IdentityProviderDescriptor Describe() => throw new NotSupportedException();
    }
}
