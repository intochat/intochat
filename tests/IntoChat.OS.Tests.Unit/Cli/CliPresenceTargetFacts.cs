using System.Security.Cryptography;
using IntoChat.OS.Cli;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Cli;

// A presence token is this machine's proof: the CLI discovers it only for a loopback kernel, never sends one (discovered or
// explicit) to another machine, and reads it from the home the kernel itself resolves.
public sealed class CliPresenceTargetFacts : IDisposable
{
    private static readonly string HomeVariable = CliProof.Variable(PresenceFile.HomeKey);
    private static readonly string FileVariable = CliProof.Variable(PresenceProof.TokenFileConfigurationKey);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "intochat-cli-presence-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) { Directory.Delete(_root, recursive: true); }
    }

    [Theory]
    [InlineData("http://os.example:5080")]
    [InlineData("https://os.example")]
    public void ADiscoveredToken_IsNotSentToAnotherMachine(string remote)
    {
        var home = Home("kernel", out _);
        var environment = Environment((HomeVariable, home));

        Assert.Null(CliProof.From(environment, new Uri(remote)));
        Assert.Null(CliOptions.Parse(["runs", "--base", remote], environment).Proof);
        Assert.NotNull(CliOptions.Parse(["runs", "--base", "http://127.0.0.1:5080"], environment).Proof);
    }

    [Theory]
    [InlineData("http://os.example:5080")]
    [InlineData("https://os.example")]
    public void AnExplicitToken_IsRefusedForAnotherMachine(string remote)
    {
        var environment = Environment((CliProof.PresenceVariable, "explicit-presence-token-explicit-presence-token"));

        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["runs", "--base", remote], environment));
        Assert.Throws<ArgumentException>(() => new NeuronsEdge(new Uri(remote), "owner", new CliProof(CliProofKind.Presence, "token")));
        Assert.NotNull(CliOptions.Parse(["runs", "--base", "https://localhost:5081"], environment).Proof);
    }

    [Fact]
    public void TheTokenFileSetting_WinsOverTheHome()
    {
        var home = Home("kernel", out _);
        var other = Home("other", out var otherToken);
        var environment = Environment((HomeVariable, home), (FileVariable, PresenceFile.Under(other)));

        Assert.Equal(otherToken, CliProof.From(environment, new Uri(CliOptions.DefaultBase))!.Value);
    }

    // The Aspire kernel keeps its home in ~/.intochat-aspire, the Desktop in ~/.intochat. The CLI reads the home the kernel is
    // told about (its home setting), and a token from the other home does not prove presence to this kernel.
    [Fact]
    public void ATokenFromAnotherKernelsHome_DoesNotProvePresence()
    {
        var profile = Path.Combine(_root, "profile");
        var desktopHome = Path.Combine(profile, ".intochat");
        var desktopToken = DesktopBootstrap.EnsurePresenceToken(PresenceFile.Under(desktopHome), createNew: true);
        var aspireHome = Home("aspire", out var aspireToken);
        var aspireKernel = new PresenceProofValidator(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [PresenceFile.HomeKey] = aspireHome })
            .Build());

        var fromProfile = CliProof.From(Environment(("USERPROFILE", profile)), new Uri(CliOptions.DefaultBase));
        var fromAspireHome = CliProof.From(Environment(("USERPROFILE", profile), (HomeVariable, aspireHome)), new Uri(CliOptions.DefaultBase));

        Assert.Equal(desktopToken, fromProfile!.Value);
        Assert.False(aspireKernel.MatchesHeader(fromProfile.Value));
        Assert.Equal(aspireToken, fromAspireHome!.Value);
        Assert.True(aspireKernel.MatchesHeader(fromAspireHome.Value));
    }

    private string Home(string name, out string token)
    {
        var home = Path.Combine(_root, name);
        var path = PresenceFile.Under(home);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var raw = RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount);
        File.WriteAllBytes(path, raw);
        token = PresenceFile.TokenOf(raw);
        return home;
    }

    private static Func<string, string?> Environment(params (string Name, string Value)[] variables)
    {
        var values = variables.ToDictionary(variable => variable.Name, variable => variable.Value);
        return name => values.GetValueOrDefault(name);
    }
}
