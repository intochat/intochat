namespace IntoChat.OS.LocalSetup.Tests.Unit;

public sealed class LauncherCommandFacts
{
    [Fact]
    public void ProfileWordsFlagsAndForwardingBehaveAsExpected()
    {
        foreach (var (word, kind) in new[]
        {
            ("local", LauncherKind.Local),
            ("preflight", LauncherKind.Preflight),
            ("reset", LauncherKind.Reset),
            ("headless", LauncherKind.Headless),
            ("custom.json", LauncherKind.ConfigFile),
            ("CUSTOM.JSON", LauncherKind.ConfigFile),
            ("default", LauncherKind.Default),
            ("bogus", LauncherKind.Unknown),
        })
        {
            var command = LauncherCommand.Parse([word]);
            Assert.Equal(kind, command.Kind);
            Assert.Equal(kind == LauncherKind.Unknown ? 2 : null, command.ImmediateExitCode);
        }

        Assert.Equal(LauncherKind.Default, LauncherCommand.Parse([]).Kind);
        Assert.True(LauncherCommand.Parse(["--json"]).Json);
        Assert.Equal(["--IntoChatOS:Shell:Enabled=false"], LauncherCommand.Parse(["headless"]).ProfileArguments());
        Assert.Equal("--IntoChatOS:ConfigFile=" + Path.GetFullPath("custom.json"), Assert.Single(LauncherCommand.Parse(["custom.json"]).ProfileArguments()));
        Assert.Empty(LauncherCommand.Parse(["default"]).ProfileArguments());

        var forwarded = LauncherCommand.Parse(["headless", "--Foo=1", "--", "--Bar=2", "--json"]);
        Assert.Equal(["--IntoChatOS:Shell:Enabled=false", "--Foo=1", "--Bar=2", "--json"], forwarded.AppHostArguments());

        var flags = LauncherCommand.Parse(["local", "--skip-preflight", "--pull", "--no-fail", "--allow-registry", "--fake", "m.json", "--model", "qwen3.5:2b", "--endpoint", "http://h:1"]);
        Assert.True(flags.SkipPreflight && flags.Pull && flags.NoFail && flags.AllowRegistry);
        Assert.Equal(("m.json", "qwen3.5:2b", "http://h:1"), (flags.Fake, flags.Model, flags.Endpoint));

        Assert.Equal(2, LauncherCommand.Parse(["preflight", "--fake"]).ImmediateExitCode);
        Assert.Equal(["--IntoChatOS:Topology=local"], LauncherCommand.Parse(["local"]).LocalAppHostArguments(true));
        Assert.Equal(["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false"], LauncherCommand.Parse(["local"]).LocalAppHostArguments(false));

        var localArgs = LauncherCommand.Parse(["local", "--model", "qwen3.5:2b", "--", "--X=1"]).LocalAppHostArguments(shellAvailable: true);
        Assert.Contains("--IntoChatOS:Local:Model=qwen3.5:2b", localArgs);
        Assert.Equal("--X=1", localArgs[^1]);
    }
}
