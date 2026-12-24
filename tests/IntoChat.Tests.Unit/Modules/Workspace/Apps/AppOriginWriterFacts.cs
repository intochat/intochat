using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps.Tests.Unit.Apps;

// ShippedApps.Is trusts Origin and Edited: an app-kind caller can never set either through Import or Replace.
public sealed class AppOriginWriterFacts
{
    private static readonly AppOrigin Shipped = new(BuiltInSoftware.Publisher, new AppSource.Shipped(), "notes", "1.0.0");

    private static SoftwareAppPackage Bundle() => new("notes", "1.0.0", new SoftwareScreenSpec("Notes", "Keep notes", [], [], []), "spec", [], "Missing.Notes, Missing");

    [Theory]
    [InlineData("import")]
    [InlineData("replace")]
    public async Task AnAppCallerCannotClaimAShippedOrigin(string call)
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        await using var os = TestHost.Local(o => o.Services = services.BuildServiceProvider()).Register<AppNeuron>();
        var app = os.Get<IApp>(new NeuronId(new BrainId("owner"), IntoChat.Host.Primitives.AppGrainType.Name, "apps/notes"));
        if (call == "replace")
        {
            try { await app.Import(Bundle()); }
            catch (Exception error) when (error is not UnauthorizedAccessException) { /* no program runtime here; the record lands */ }
        }

        using (os.Edge.Enter(os.Edge.App("owner/apps/notes", new IntoChat.Access.Actor.Person("a1", "owner"), new BrainId("owner"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => call == "import" ? app.Import(Bundle(), Shipped) : app.Replace(Bundle(), Shipped));
        }

        var read = await app.Read();
        Assert.Null(read.Origin);
    }
}
