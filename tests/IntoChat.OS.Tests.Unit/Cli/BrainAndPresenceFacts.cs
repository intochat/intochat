using System.Buffers.Text;
using System.Security.Cryptography;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Client;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.GitHub;
using Microsoft.Extensions.Configuration;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Unit.Cli;

public sealed class BrainAndPresenceFacts
{
    public interface IUnattributedContract;

    [Fact]
    public void Get_ResolvesTheContractsDefaultNeuronKey_TheSameKeySlotsBind()
    {
        using var brain = new Brain("facts", new Uri("http://127.0.0.1:9"), "owner");

        Assert.Equal(IMemory.DefaultKey, TargetOf(brain.Get<IMemory>()).Key);
        Assert.Equal(ITasks.DefaultKey, TargetOf(brain.Get<ITasks>()).Key);
    }

    private static readonly string HomeVariable = CliProof.Variable(PresenceFile.HomeKey);

    [Fact]
    public void Get_WithoutADefaultNeuronKey_ThrowsInsteadOfGuessing()
    {
        using var brain = new Brain("facts", new Uri("http://127.0.0.1:9"), "owner");

        var error = Assert.Throws<InvalidOperationException>(brain.Get<IUnattributedContract>);
        Assert.Contains(nameof(IUnattributedContract), error.Message, StringComparison.Ordinal);
    }

    private static DigitalBrain.NeuronId TargetOf<T>(T proxy) where T : class => ((NeuronProxy)(object)proxy).Target;

    [DigitalBrain.Signal("control.clicked")]
    private sealed record ControlClickedSignal : DigitalBrain.Signal;

    [DigitalBrain.Signal("tasks.changed")]
    private sealed record TasksChangedSignal : DigitalBrain.Signal;

    [Fact]
    public async Task FollowCall_EncodesMultipleAliasesAndOptionalPublisher_ForProtobufFollowRequest()
    {
        var withPublisherBytes = await CaptureFollowFrameAsync(
            new DigitalBrain.NeuronId(new DigitalBrain.BrainId("owner"), "control.button", "app.demo/send"),
            [typeof(ControlClickedSignal), typeof(TasksChangedSignal)]);
        var parsed = IntoChat.OS.Kernel.Platform.Proto.FollowRequest.Parser.ParseFrom(withPublisherBytes.AsSpan(5));
        Assert.Equal("owner", parsed.BrainId);
        Assert.Equal("bot", parsed.Script);
        Assert.Equal(["control.clicked", "tasks.changed"], parsed.SignalAliases.ToArray());
        Assert.Equal("owner/control.button/app.demo/send", parsed.Publisher);

        var brainWideBytes = await CaptureFollowFrameAsync(null, [typeof(TasksChangedSignal)]);
        var parsedWide = IntoChat.OS.Kernel.Platform.Proto.FollowRequest.Parser.ParseFrom(brainWideBytes.AsSpan(5));
        Assert.Equal(string.Empty, parsedWide.Publisher);
    }

    private static async Task<byte[]> CaptureFollowFrameAsync(DigitalBrain.NeuronId? from, Type[] signalTypes)
    {
        using var cts = new CancellationTokenSource();
        byte[]? captured = null;
        using var handler = new CaptureFollowHandler(bytes =>
        {
            captured = bytes;
            cts.Cancel();
        });
        using var brain = new Brain("bot", new Uri("http://127.0.0.1:5080"), "owner", handler: handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in brain.On(from, signalTypes, cts.Token))
            {
            }
        });
        return Assert.IsType<byte[]>(captured);
    }

    private sealed class CaptureFollowHandler(Action<byte[]> onBody) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var bytes = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            onBody(bytes);
            cancellationToken.ThrowIfCancellationRequested();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }

    [Fact]
    public void CliProof_AutoDiscoversLocalPresence_FromTheKernelsHome()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), "intochat-presence-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var runDir = Path.Combine(tempHome, "run");
            Directory.CreateDirectory(runDir);
            var raw = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(Path.Combine(runDir, "presence"), raw);

            var env = new Dictionary<string, string> { [HomeVariable] = tempHome };
            var proof = CliProof.From(name => env.GetValueOrDefault(name), new Uri(CliProof.DefaultBase));

            Assert.NotNull(proof);
            Assert.Equal(CliProofKind.Presence, proof.Kind);
            Assert.Equal(Base64Url.EncodeToString(raw), proof.Value);
        }
        finally
        {
            if (Directory.Exists(tempHome)) { Directory.Delete(tempHome, recursive: true); }
        }
    }

    [Fact]
    public void CliProof_AutoDiscoversLocalPresence_FromUserProfile_AndHonorsExplicitOverride()
    {
        var tempProfile = Path.Combine(Path.GetTempPath(), "intochat-profile-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var runDir = Path.Combine(tempProfile, ".intochat", "run");
            Directory.CreateDirectory(runDir);
            var raw = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(Path.Combine(runDir, "presence"), raw);

            var env = new Dictionary<string, string> { ["USERPROFILE"] = tempProfile };
            var discovered = CliProof.From(name => env.GetValueOrDefault(name), new Uri(CliProof.DefaultBase));
            Assert.Equal(new CliProof(CliProofKind.Presence, Base64Url.EncodeToString(raw)), discovered);

            env[CliProof.PresenceVariable] = "explicit-override-token";
            var overridden = CliProof.From(name => env.GetValueOrDefault(name), new Uri(CliProof.DefaultBase));
            Assert.Equal(new CliProof(CliProofKind.Presence, "explicit-override-token"), overridden);
        }
        finally
        {
            if (Directory.Exists(tempProfile)) { Directory.Delete(tempProfile, recursive: true); }
        }
    }

    [Fact]
    public void CliProof_ReturnsNull_WhenPresenceFileIsMissingOrEmpty()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), "intochat-empty-presence-" + Guid.NewGuid().ToString("N"));
        try
        {
            var env = new Dictionary<string, string> { [HomeVariable] = tempHome };
            Assert.Null(CliProof.From(name => env.GetValueOrDefault(name), new Uri(CliProof.DefaultBase)));

            var runDir = Path.Combine(tempHome, "run");
            Directory.CreateDirectory(runDir);
            File.WriteAllBytes(Path.Combine(runDir, "presence"), []);
            Assert.Null(CliProof.From(name => env.GetValueOrDefault(name), new Uri(CliProof.DefaultBase)));
        }
        finally
        {
            if (Directory.Exists(tempHome)) { Directory.Delete(tempHome, recursive: true); }
        }
    }

    [Fact]
    public void CliProof_FromPresenceFile_IsAcceptedByTheValidator()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), "intochat-desktop-presence-" + Guid.NewGuid().ToString("N"));
        try
        {
            var presenceFile = Path.Combine(tempHome, "run", "presence");
            Directory.CreateDirectory(Path.GetDirectoryName(presenceFile)!);
            var raw = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(presenceFile, raw);
            var expectedToken = Base64Url.EncodeToString(raw);
            var validator = new PresenceProofValidator(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [PresenceFile.HomeKey] = tempHome })
                .Build());

            var env = new Dictionary<string, string> { [HomeVariable] = tempHome };
            var proof = CliProof.From(name => env.GetValueOrDefault(name), new Uri(CliProof.DefaultBase));

            Assert.NotNull(proof);
            Assert.True(validator.MatchesHeader(proof.Value));
            Assert.Equal(expectedToken, proof.Value);
        }
        finally
        {
            if (Directory.Exists(tempHome)) { Directory.Delete(tempHome, recursive: true); }
        }
    }
}
