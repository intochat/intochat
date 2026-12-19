using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Modules.Microsoft.Windows.Tests.Unit;

public sealed class HostilePathFacts
{
    [Theory]
    [InlineData(@"C:\work", @"C:\work\src\Program.cs", true, true)]
    [InlineData(@"C:\work", @"C:\work\..\Windows\System32\cmd.exe", true, false)]
    [InlineData(@"C:\work", @"\\?\C:\Windows\win.ini", true, false)]
    [InlineData(@"C:\work", @"C:\work-sibling\secret.txt", true, false)]
    [InlineData("/work", "/work/src/Program.cs", false, true)]
    [InlineData("/work", "/work/../../etc/passwd", false, false)]
    [InlineData("/work", "/work-sibling/secret.txt", false, false)]
    public void TraversalAndSiblingPrefixEscapesAreDenied(string root, string input, bool windows, bool allowed)
    {
        var flavor = windows ? PathFlavor.Windows : PathFlavor.Unix;
        if (allowed)
        {
            var resolved = PathConfinement.Resolve([root], input, flavor);
            Assert.NotEmpty(resolved);
        }
        else
        {
            var denied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve([root], input, flavor));
            Assert.Equal(ConfinementDenied.FixedMessage, denied.Message);
        }
    }

    [Fact]
    public void InjectedStateAndSecretsDirectoriesAreDenied()
    {
        var windows = OperatingSystem.IsWindows();
        var state = windows ? @"D:\os-state" : "/os-state";
        var secrets = windows ? @"D:\os-secrets" : "/os-secrets";
        var flavor = windows ? PathFlavor.Windows : PathFlavor.Unix;
        var held = windows ? @"D:\" : "/";
        var statePath = windows ? @"D:\os-state\brain" : "/os-state/brain";
        var secretPath = windows ? @"D:\os-secrets\key" : "/os-secrets/key";
        var stateDenied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve([held], statePath, flavor, state, secrets));
        var secretDenied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve([held], secretPath, flavor, state, secrets));
        Assert.Equal(ConfinementReason.HardDeny, stateDenied.Reason);
        Assert.Equal(ConfinementReason.HardDeny, secretDenied.Reason);
    }
}
