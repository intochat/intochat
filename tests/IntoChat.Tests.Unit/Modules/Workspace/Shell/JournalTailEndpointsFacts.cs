using System.Net;
using DigitalBrain;
using IntoChat.Neurons;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Units;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TestHost = IntoChat.Testing.TestHost;

namespace IntoChat.Modules.Flutter;

// The debugger's journal tail route is the framework's route (mapped by MapModuleHttpSurfaces, which the os host calls).
public sealed class JournalTailEndpointsFacts
{
    private const string Brain = "owner";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ISynapseCatalogSource Catalog = new SynapseCatalogSource(SynapseCatalog.Scan(typeof(CounterUnit).Assembly));

    private static async Task<TestHost> UnitOnTestOS()
    {
        var os = TestHost.Local().Register(typeof(CounterUnit).Assembly);
        os.Confirmations.ApproveAll();
        await os.Get<IInstalls>(NeuronId.Parse("owner/synapse.installs/default")).Install(new InstallRequest("ctr", new Dictionary<string, string>()), Ct);
        await os.Idle();
        await os.Get<IKicker>(NeuronId.Parse("owner/kicker/a")).Kick();
        await os.Idle();
        return os;
    }

    [Fact]
    public async Task TheFrameworksTailRouteIsMappedBehindASession()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        await using var os = await UnitOnTestOS();
        await using var app = await Start(os, new Access { Allowed = true });
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().Select(route => route.RoutePattern.RawText).ToArray();
        var anonymous = await client.GetAsync("/brains/owner/journal/tail", Ct);

        Assert.Contains("/brains/{brainId}/journal/tail", routes);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private static async Task<WebApplication> Start(TestHost os, Access access)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(JournalTailEndpointsFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IBrainAccess>(access);
        builder.Services.AddSingleton<INeuronProxies>(new TestOSBrain(os));
        builder.Services.AddSingleton(Catalog);
        builder.Services.AddSingleton(IntoChat.Tests.TestEdge.Callers);
        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            var caller = IntoChat.Tests.TestEdge.Authority.Person("ada", "owner", new BrainId(Brain));
            using (IntoChat.Tests.TestEdge.Authority.Enter(caller))
            {
                await next(http);
            }
        });
        app.MapModuleHttpSurfaces();
        await app.StartAsync(Ct);
        return app;
    }

    private sealed class Access : IBrainAccess
    {
        public bool Allowed { get; set; }

        public ValueTask<IntoChat.Capabilities.Identity.Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IntoChat.Capabilities.Identity.Member?>(Allowed ? new IntoChat.Capabilities.Identity.Member { PrincipalId = principalId, AccountId = accountId, BrainId = brainId, Role = IntoChat.Capabilities.Identity.MemberRole.Owner, DisplayName = principalId } : null);
    }

    private sealed class TestOSBrain(TestHost os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
    }
}
