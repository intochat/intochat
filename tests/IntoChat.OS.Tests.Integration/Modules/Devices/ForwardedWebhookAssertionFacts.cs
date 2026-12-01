using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Integration.Modules.Devices;

// The production check behind POST /hooks/github/{hook} for a forward from IntoChat Cloud: the identity module's
// IServiceAssertions.VerifyForwardedWebhook runs WebhookGate.Admit with the trusted issuer's key for the hook URL's origin and the
// brain, then spends the assertion's jti in the persistent replay ledger, on a real silo. A replay of the same assertion is refused.
public sealed class ForwardedWebhookAssertionFacts(CloudEdgeHost os) : IClassFixture<CloudEdgeHost>
{
    private const string HookOrigin = "https://hooks.example.test";
    private const string Path = "/hooks/github/0123456789abcdef0123456789abcdef";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"action":"suspend","installation":{"id":9001},"repositories":[{"id":12345}]}""");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceAssertions Assertions => os.Host.Services.GetRequiredService<IServiceAssertions>();

    private string Forward(string jti, string? brain = null, string operation = WebhookRoutes.ForwardOperation, byte[]? body = null, ECDsa? key = null)
        => ServiceAssertion.Scheme + " " + ServiceAssertion.Sign(new ServiceAssertionClaims(CloudEdgeHost.Cloud, HookOrigin, operation,
            ServiceAssertion.Request("POST", Path, body ?? Body), jti, DateTimeOffset.UtcNow.AddSeconds(30), brain ?? os.Brain), key ?? os.CloudKey, TimeProvider.System);

    [Fact]
    public async Task AForwardIsAdmittedOnceAndItsReplayWithTheSameJtiIsRefused()
    {
        var forward = Forward("forward-jti-" + Guid.NewGuid().ToString("N"));

        Assert.Equal(CloudEdgeHost.Cloud, await Assertions.VerifyForwardedWebhook(forward, HookOrigin, os.Brain, Path, Body, Ct));
        Assert.Null(await Assertions.VerifyForwardedWebhook(forward, HookOrigin, os.Brain, Path, Body, Ct));
    }

    [Fact]
    public async Task AForwardForAnotherBrainOperationBodyOriginOrKeyIsRefused()
    {
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Null(await Assertions.VerifyForwardedWebhook(Forward(Jti(), brain: "someone-else"), HookOrigin, os.Brain, Path, Body, Ct));
        Assert.Null(await Assertions.VerifyForwardedWebhook(Forward(Jti(), operation: "devices.enrollment.redeem"), HookOrigin, os.Brain, Path, Body, Ct));
        Assert.Null(await Assertions.VerifyForwardedWebhook(Forward(Jti(), body: [.. Body, (byte)' ']), HookOrigin, os.Brain, Path, Body, Ct));
        Assert.Null(await Assertions.VerifyForwardedWebhook(Forward(Jti()), "https://elsewhere.example.test", os.Brain, Path, Body, Ct));
        Assert.Null(await Assertions.VerifyForwardedWebhook(Forward(Jti(), key: stranger), HookOrigin, os.Brain, Path, Body, Ct));
        Assert.Null(await Assertions.VerifyForwardedWebhook(null, HookOrigin, os.Brain, Path, Body, Ct));
    }

    private static string Jti() => "forward-jti-" + Guid.NewGuid().ToString("N");
}
