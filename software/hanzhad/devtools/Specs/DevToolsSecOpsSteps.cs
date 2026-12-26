using Hanzhad.Software.DevTools.Contracts;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace Hanzhad.Software.DevTools.Specs;

[Binding]
public sealed class DevToolsSecOpsSteps : IAsyncDisposable
{
    private SoftwareTestHarness<DevToolsSoftware>? _harness;
    private string? _workspace;
    private string? _slotId;
    private DevContainerExecResult? _lastExec;
    private Exception? _lastException;

    [When(@"""(.*)"" acquires a warm DevContainer slot and runs env with a sensitive key set")]
    public async Task WhenAcquiresSlotAndRunsEnv(string user)
    {
        _workspace = Path.Combine(Path.GetTempPath(), $"devtools-spec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_workspace);

        const string secretKey = "DEVTOOLS_SPEC_API_SECRET";
        Environment.SetEnvironmentVariable(secretKey, "super-secret-value");
        try
        {
            _harness = await SoftwareTestHarness<DevToolsSoftware>.StartAsync(
                SoftwareRuntimeMode.OrleansTestCluster,
                defaultBrain: user);

            var pool = _harness.Get<IDevContainerPool>();
            var lease = await pool.AcquireWarmSlotAsync(_workspace, "main");
            _slotId = lease.SlotId;
            string[] cmd = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "set"] : ["/usr/bin/env"];
            _lastExec = await pool.ExecAsync(_slotId, cmd);
        }
        finally
        {
            Environment.SetEnvironmentVariable(secretKey, null);
        }
    }

    [Then(@"the child environment contains zero sensitive variables")]
    public void ThenChildEnvHasZeroSensitiveVars()
    {
        Assert.NotNull(_lastExec);
        Assert.Equal(0, _lastExec!.ExitCode);
        Assert.DoesNotContain("DEVTOOLS_SPEC_API_SECRET", _lastExec.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("super-secret-value", _lastExec.Stdout, StringComparison.Ordinal);
    }

    [When(@"""(.*)"" calls DevContainerPool\.ExecAsync with workdir ""(.*)""")]
    public async Task WhenCallsExecWithWorkdir(string _, string workdir)
    {
        _lastException = null;
        try
        {
            string[] cmd = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "echo", "ok"] : ["/bin/echo", "ok"];
            await _harness!.Get<IDevContainerPool>().ExecAsync(_slotId!, cmd, workdir);
        }
        catch (UnauthorizedAccessException ex)
        {
            _lastException = ex;
        }
    }

    [Then(@"UnauthorizedAccessException is thrown")]
    public void ThenUnauthorizedAccessThrown()
        => Assert.IsType<UnauthorizedAccessException>(_lastException);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }

        if (_workspace is not null && Directory.Exists(_workspace))
        {
            try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
        }
    }
}
