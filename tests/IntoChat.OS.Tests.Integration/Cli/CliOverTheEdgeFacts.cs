using System.Net;
using DigitalBrain.Confirmation;
using DigitalBrain.Runtime.Orleans;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Web;
using IntoChat.OS.Cli;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Tests.Integration.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Runtime;

namespace IntoChat.OS.Tests.Integration.Cli;

// Every command of the command-line host against a real in-process kernel: its own Kestrel edge on an ephemeral loopback port
// and its own silo. The CLI holds no cluster client; it reaches the kernel through the gRPC neuron channel as the app "cli" for
// the person its proof names, or through the HTTP edge as that person.
[Trait("Category", "AccessFindings")]
public sealed class CliOverTheEdgeFacts(CliOverTheEdgeFacts.Kernel kernel) : IClassFixture<CliOverTheEdgeFacts.Kernel>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The kernel is the full OS composition on the local topology, as the Desktop and a local brain start it: no gateway port is
    // configured, so the silo opens no Orleans gateway listener, and the CLI still reaches everything through the edge.
    [Fact]
    public async Task TheKernel_OpensNoOrleansGateway()
    {
        Assert.Equal(TopologyContext.NoGateway, kernel.Harness.Services.GetRequiredService<IOptions<EndpointOptions>>().Value.GatewayPort);
        Assert.Null(kernel.Harness.Services.GetRequiredService<ILocalSiloDetails>().GatewayAddress);
        Assert.False(await Listens(kernel.Harness.GatewayPort), "Nothing listens on the port the harness reserved for a gateway.");
    }

    // A loopback connect to the port this harness reserved itself; nothing else on the machine is probed.
    internal static async Task<bool> Listens(int port)
    {
        using var client = new System.Net.Sockets.TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
            return true;
        }
        catch (System.Net.Sockets.SocketException) { return false; }
    }

    // A script name has no '@': it separates a script from the publisher in a follow's subscriber key, so the edge refuses such a
    // name before it opens any cursor.
    [Fact]
    public async Task Follow_OfAScriptNamedWithAnAtSign_IsRefusedAsInvalid()
    {
        using var asCli = new NeuronsEdge(kernel.Harness.BaseAddress, kernel.Harness.Scope, new CliProof(CliProofKind.Presence, kernel.Harness.PresenceToken));
        using var follow = asCli.Follow($"poems@{kernel.Harness.Scope}/control.button/send", ["tasks.changed"], null, Ct);
        var refused = await Assert.ThrowsAsync<RpcException>(() => follow.ResponseStream.MoveNext(Ct));
        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("deny")]
    public async Task ApproveAndDeny_AnswerAsThePerson_OverTheHttpEdge(string verb)
    {
        var (_, output, error) = await Cli(kernel.Presence, verb, "no-such-plan");

        Assert.Equal("", error);
        // The edge took the person and handed the answer to the brain; an unknown plan is the brain's answer, not a refusal.
        Assert.DoesNotMatch("^40[13] ", output);
        Assert.EndsWith($"{(verb == "approve" ? "approved" : "denied")} no-such-plan", output.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAProof_TheKernelAnswersUnauthenticated()
    {
        using var asCli = new NeuronsEdge(kernel.Harness.BaseAddress, kernel.Harness.Scope, proof: null);
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            asCli.Call(typeof(IConfirmationInbox), IConfirmationInbox.Key(kernel.Harness.Scope), nameof(IConfirmationInbox.Read),
                new EmptyArgs(), CliRequestJsonContext.Default.EmptyArgs, CliReplyJsonContext.Default.JsonElement, Ct));

        Assert.Equal(StatusCode.Unauthenticated, refused.StatusCode);
    }

    [Fact]
    public async Task WithAWrongPresenceToken_TheKernelAnswersUnauthenticated()
    {
        using var asCli = new NeuronsEdge(kernel.Harness.BaseAddress, kernel.Harness.Scope, new CliProof(CliProofKind.Presence, "not-the-token-not-the-token-not-the-token"));
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            asCli.Call(typeof(IConfirmationInbox), IConfirmationInbox.Key(kernel.Harness.Scope), nameof(IConfirmationInbox.Read),
                new EmptyArgs(), CliRequestJsonContext.Default.EmptyArgs, CliReplyJsonContext.Default.JsonElement, Ct));

        Assert.Equal(StatusCode.Unauthenticated, refused.StatusCode);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("deny")]
    public async Task ApproveAndDeny_WithoutAProof_AreUnauthorized(string verb)
    {
        var (code, output, _) = await Cli(environment: null, verb, "no-such-plan");

        Assert.Equal(1, code);
        Assert.StartsWith("401 ", output, StringComparison.Ordinal);
    }

    // The narrowing is real: as the app "cli" the owner reaches only what the brain grants that app, so the confirmation inbox,
    // which the same person reads as themself, is refused.
    [Fact]
    public async Task TheCli_IsTheCliApp_NotThePerson()
    {
        using var asCli = new NeuronsEdge(kernel.Harness.BaseAddress, kernel.Harness.Scope, new CliProof(CliProofKind.Presence, kernel.Harness.PresenceToken));
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            asCli.Call(typeof(IConfirmationInbox), IConfirmationInbox.Key(kernel.Harness.Scope), nameof(IConfirmationInbox.Read),
                new EmptyArgs(), CliRequestJsonContext.Default.EmptyArgs, CliReplyJsonContext.Default.JsonElement, Ct));
        Assert.Equal(StatusCode.PermissionDenied, refused.StatusCode);

        var asPerson = await Neurons(kernel, appHeader: null).CallAsync(ReadInbox(kernel.Harness.Scope), cancellationToken: Ct);
        Assert.False(asPerson.Result.IsEmpty);
    }

    [Theory]
    [InlineData("assistant")]
    [InlineData("guest")]
    [InlineData("kernel")]
    [InlineData("identity")]
    [InlineData("")]
    public async Task AnAppHeader_CanNameOnlyTheCliApp(string app)
    {
        var refused = await Assert.ThrowsAsync<RpcException>(async () =>
            await Neurons(kernel, appHeader: app).CallAsync(ReadInbox(kernel.Harness.Scope), cancellationToken: Ct));

        Assert.Equal(StatusCode.PermissionDenied, refused.StatusCode);
    }

    [Fact]
    public async Task AnAppHeader_WithoutAProof_GrantsNothing()
    {
        var client = new Neurons.NeuronsClient(GrpcChannel.ForAddress(kernel.Harness.BaseAddress, new GrpcChannelOptions
        {
            HttpHandler = new GrpcWebHandler(GrpcWebMode.GrpcWeb, new HttpClientHandler()),
            HttpVersion = HttpVersion.Version11,
        }));

        var refused = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.CallAsync(ReadInbox(kernel.Harness.Scope), new Metadata { { ActingApp.HeaderName, "cli" } }, cancellationToken: Ct));

        Assert.Equal(StatusCode.Unauthenticated, refused.StatusCode);
    }

    private static CallRequest ReadInbox(string brain) => new()
    {
        BrainId = brain,
        Contract = typeof(IConfirmationInbox).FullName,
        Key = IConfirmationInbox.Key(brain),
        Method = nameof(IConfirmationInbox.Read),
        Arguments = ByteString.CopyFromUtf8("{}"),
    };

    private static Neurons.NeuronsClient Neurons(Kernel kernel, string? appHeader)
    {
        var headers = new Metadata { { PresenceProof.HeaderName, kernel.Harness.PresenceToken } };
        if (appHeader is not null) { headers.Add(ActingApp.HeaderName, appHeader); }
        var channel = GrpcChannel.ForAddress(kernel.Harness.BaseAddress, new GrpcChannelOptions
        {
            HttpHandler = new GrpcWebHandler(GrpcWebMode.GrpcWeb, new HeaderHandler(headers)),
            HttpVersion = HttpVersion.Version11,
        });
        return new Neurons.NeuronsClient(channel);
    }

    private sealed class HeaderHandler(Metadata headers) : DelegatingHandler(new HttpClientHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            foreach (var header in headers) { request.Headers.TryAddWithoutValidation(header.Key, header.Value); }
            return base.SendAsync(request, cancellationToken);
        }
    }

    private async Task<(int Code, string Output, string Error)> Cli(Dictionary<string, string>? environment, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var variables = new Dictionary<string, string>(environment ?? [], StringComparer.Ordinal)
        {
            ["INTOCHAT_BASE"] = kernel.Harness.BaseAddress.ToString(),
            ["INTOCHAT_BRAIN"] = kernel.Harness.Scope,
        };
        var code = await CliCommands.Run(args, output, error, name => variables.GetValueOrDefault(name));
        return (code, output.ToString(), error.ToString());
    }

    public sealed class Kernel : IAsyncLifetime
    {
        internal Gate20EdgeApprovalWallFacts.EdgeKernelHarness Harness { get; private set; } = null!;

        internal Dictionary<string, string> Presence => new() { [CliProof.PresenceVariable] = Harness.PresenceToken };

        public async ValueTask InitializeAsync() => Harness = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(CancellationToken.None);

        public async ValueTask DisposeAsync()
        {
            if (Harness is not null) { await Harness.DisposeAsync(); }
        }
    }
}
