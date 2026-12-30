using System.Collections;
using System.Text.Json;
using Hanzhad.Software.DevTools.Contracts;
using Hanzhad.Software.DevTools.Internal;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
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
    private string _lastScreenJson = string.Empty;
    private TestMeterCollector? _meterCollector;

    [When(@"""(.*)"" acquires a warm DevContainer slot and runs env with a sensitive key set")]
    public async Task WhenAcquiresSlotAndRunsEnv(string user)
    {
        _workspace = Path.Combine(Path.GetTempPath(), $"devtools-spec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_workspace);

        const string secretKey = "DEVTOOLS_SPEC_API_SECRET";
        var testEnv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                testEnv[key] = value;
            }
        }

        testEnv[secretKey] = "super-secret-value";

        _harness = await SoftwareTestHarness<DevToolsSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services => services.AddSingleton<IDevContainerEnvironmentProvider>(
                new StaticDevContainerEnvironmentProvider(testEnv)));

        var pool = _harness.Get<IDevContainerPool>();
        var lease = await pool.AcquireWarmSlotAsync(_workspace, "main");
        _slotId = lease.SlotId;
        string[] cmd = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "set"] : ["/usr/bin/env"];
        _lastExec = await pool.ExecAsync(_slotId, cmd);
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

    [Given(@"the owner opens ""(.*)""")]
    public async Task GivenOwnerOpensDevTools(string screenAlias)
    {
        Assert.Equal("app.devtools", screenAlias);
        _meterCollector?.Dispose();
        _meterCollector = new TestMeterCollector("intochat.devtools.health_checks");

        _harness = await SoftwareTestHarness<DevToolsSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner");
        var screen = _harness.Get<IDevToolsScreen>("default");
        await screen.Open();
        await screen.Dispatch(new Command(".", "devtools.ui.refresh"));
    }

    [When(@"the owner clicks ""Open UI"" on ""(.*)""")]
    public async Task WhenOwnerClicksOpenUi(string serviceName)
    {
        var serviceId = serviceName.Contains("Orleans", StringComparison.OrdinalIgnoreCase) ? "orleans" : "aspire";
        var screen = _harness!.Get<IDevToolsScreen>("default");
        await screen.Dispatch(new Command(".", "devtools.ui.open-ui", JsonDocument.Parse($"{{\"serviceId\":\"{serviceId}\"}}").RootElement));
        var view = await screen.Read();
        Assert.NotNull(view);
        _lastScreenJson = view!.View.GetRawText();
    }

    [Then(@"the Embedded Inspector viewport opens with a ""(.*)"" control")]
    public async Task ThenEmbeddedInspectorOpensWithBack(string backLabel)
    {
        Assert.Contains("viewport:devtools-inspector", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(backLabel, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("btn:back-to-stack", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(_meterCollector!.GetLongSum("intochat.devtools.health_checks") >= 1, "Expected intochat.devtools.health_checks >= 1.");

        var screen = _harness!.Get<IDevToolsScreen>("default");
        await screen.Dispatch(new Command(".", "devtools.ui.back-to-stack"));
        var backView = await screen.Read();
        Assert.Contains("DevTools Stack Launchpad", backView!.View.GetRawText(), StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        _meterCollector?.Dispose();
        _meterCollector = null;

        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }

        if (_workspace is not null && Directory.Exists(_workspace))
        {
            try { Directory.Delete(_workspace, recursive: true); } catch (IOException) { }
        }
    }

    private sealed class StaticDevContainerEnvironmentProvider(IReadOnlyDictionary<string, string> environment)
        : IDevContainerEnvironmentProvider
    {
        public IReadOnlyDictionary<string, string> GetEnvironmentVariables() => environment;
    }
}
