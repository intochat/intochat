namespace IntoChat.OS.LocalSetup.Tests.Unit;

public sealed class HostChecksFacts
{
    [Fact]
    public void ParseDistrosHandlesBomAndDefaultMarker()
    {
        var bytes = System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("  NAME STATE VERSION\r\n* Debian Stopped 2\r\n")).ToArray();
        Assert.Equal(["Debian"], Checks.WslCheck.ParseDistros(bytes));
    }

    [Fact]
    public async Task WslIsSkippedOffWindows()
    {
        var environment = FakeProbeEnvironment.FromJson("""{ "os": "linux", "freeBytes": { "*": 100000000000 } }""");
        var report = await Preflight.CollectAsync(environment, new PreflightOptions(new LocalModelOptions(), false, "repo"), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(report.Results, result => result.Id == "wsl");
    }

    [Fact]
    public async Task ShellPortsAreCheckedOnlyWhenTheShellIsEnabled()
    {
        var json = """{ "os": "linux", "boundPorts": [54721], "freeBytes": { "*": 100000000000 } }""";
        var with = await Preflight.CollectAsync(FakeProbeEnvironment.FromJson(json), new PreflightOptions(new LocalModelOptions(), true, "repo"), TestContext.Current.CancellationToken);
        var without = await Preflight.CollectAsync(FakeProbeEnvironment.FromJson(json), new PreflightOptions(new LocalModelOptions(), false, "repo"), TestContext.Current.CancellationToken);
        Assert.Contains(with.Results, result => result.Id == "port-54721" && result.Status == CheckStatus.Fail);
        Assert.DoesNotContain(without.Results, result => result.Id == "port-54721");
    }
}
