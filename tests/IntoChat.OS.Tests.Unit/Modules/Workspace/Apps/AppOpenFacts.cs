using DigitalBrain;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Apps;

// A shell opens every app with a parameterless open. An app that declares no open answers it (opening is idempotent) instead of
// refusing it as an undeclared operation; any other undeclared operation is still refused.
public sealed class AppOpenFacts
{
    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("\"\"")]
    public async Task AParameterlessOpenOfAnAppWithoutOpenIsAnswered(string input)
    {
        using var owner = Owner();
        await using var os = Host();
        var app = await Notes(os);

        Assert.NotEqual(Guid.Empty, await app.Request("open", input));
    }

    [Fact]
    public async Task AnUndeclaredOperationIsStillRefused()
    {
        using var owner = Owner();
        await using var os = Host();
        var app = await Notes(os);

        Assert.Contains("is not an operation", (await Assert.ThrowsAnyAsync<Exception>(() => app.Request("delete-everything", ""))).Message, StringComparison.Ordinal);
        Assert.Contains("is not an operation", (await Assert.ThrowsAnyAsync<Exception>(() => app.Request("open", "{\"view\":\"secret\"}"))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("open", "", true)]
    [InlineData("open", " {} ", true)]
    [InlineData("open", "greet", false)]
    [InlineData("Open", "", false)]
    [InlineData("send", "", false)]
    public void OnlyAnOpenWithADefaultPayloadIsParameterless(string operation, string input, bool expected)
        => Assert.Equal(expected, AppNeuron.IsParameterlessOpen(operation, input));

    private static TestOS Host()
    {
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        return TestOS.Local(o => o.Services = services.BuildServiceProvider()).Register<AppNeuron>();
    }

    private static IDisposable Owner()
        => IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));

    private static async Task<IApp> Notes(TestOS os)
    {
        var id = new NeuronId(new BrainId("owner"), IntoChat.OS.Host.Primitives.AppGrainType.Name, IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId("owner"), "notes").Key);
        var app = os.Get<IApp>(id);
        var bundle = new AppBundle("notes", "1.0.0", new AppManifest("Notes", "Keep notes", [], [], []), "spec", [], "Missing.Notes, Missing");
        try { await app.Import(bundle); }
        catch (Exception) { /* the unit host has no program runtime; the record the request reads is still written */ }
        return app;
    }
}
