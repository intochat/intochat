using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.Aspire.Candidates;
using IntoChat.Aspire;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

public sealed class AspireFacts
{
    [Fact]
    public void TheDefaultOptionsValidate()
        => new AspireOptions().Validate();

    [Fact]
    public void ARollStepBudgetOfZeroOrLessIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { SiloStepBudget = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { SiloStepBudget = TimeSpan.FromSeconds(-1) }.Validate());
    }

    [Fact]
    public void TheCommandConfirmationExpiryDefaultsToTheFrameworksDefaultExpiry()
        => Assert.Equal(DigitalBrain.Confirmation.ConfirmationRules.DefaultExpiry, new AspireOptions().CommandConfirmationExpiry);

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:01")]
    [InlineData("7.00:00:01")]
    public void ACommandConfirmationExpiryOfZeroNegativeOrMoreThanSevenDaysIsRefused(string value)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { CommandConfirmationExpiry = TimeSpan.Parse(value, System.Globalization.CultureInfo.InvariantCulture) }.Validate());

    [Theory]
    [InlineData("00:00:30")]
    [InlineData("7.00:00:00")]
    public void ACommandConfirmationExpiryFromThirtySecondsToSevenDaysValidates(string value)
        => new AspireOptions { CommandConfirmationExpiry = TimeSpan.Parse(value, System.Globalization.CultureInfo.InvariantCulture) }.Validate();

    [Fact]
    public void ACommandTimeoutOfZeroOrLessIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { CommandTimeout = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { CommandTimeout = TimeSpan.FromSeconds(-1) }.Validate());
    }

    [Fact]
    public void AClusterSamplingIntervalOfZeroOrLessIsRefused()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { ClusterSampling = TimeSpan.Zero }.Validate());

    [Fact]
    public void ANewCandidateQueueHasNothingLiveAndNothingQueued()
    {
        var state = new CandidateQueueState();

        Assert.Null(state.Live);
        Assert.Empty(state.Queue);
    }

    [Fact]
    public void AQueueStateChangesByCopyingAndNeverMutatesTheOriginal()
    {
        var idle = new CandidateQueueState();

        var queued = idle with { Queue = ["c1", "c2"] };
        var promoted = queued with { Live = "c1", Queue = [.. queued.Queue.Skip(1)] };

        Assert.Empty(idle.Queue);
        Assert.Equal(["c1", "c2"], queued.Queue);
        Assert.Equal("c1", promoted.Live);
        Assert.Equal(["c2"], promoted.Queue);
    }

    [Fact]
    public async Task AspireNeuronRecordsLogsAndTracesAndReportsDisconnectedWithoutABridge()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        await using var os = TestOS.Local();
        os.Register<AspireNeuron>();
        var aspire = os.Get<IAspire>(new NeuronId(new BrainId("local"), "aspire", "aspire"));

        var resources = await aspire.Resources();
        Assert.False(resources.Connected);
        Assert.Empty(resources.Items);

        await aspire.RecordLogAsync(new AspireLogEntry(DateTimeOffset.UtcNow, "os", "Error", "NullReferenceException in CalculatorApp", "System.NullReferenceException"));
        await aspire.RecordTraceAsync(new AspireTraceSpan("trace-1", "span-1", "os", "calculator.add", "Error", 1250, "DivideByZeroException"));
    }

    [Fact]
    public void TheKernelRuleNamesTheSameStringsAsTheAppHost()
    {
        // Mirrors IntoChat.OS.Aspire.Hosting.ResourceNames (OsInstances): two assemblies, one rule.
        Assert.True(KernelNames.IsInstance("os", "os"));
        Assert.True(KernelNames.IsInstance("os-a", "os"));
        Assert.True(KernelNames.IsInstance("os-b", "os"));
        Assert.False(KernelNames.IsInstance("os-gateway", "os"));
        Assert.False(KernelNames.IsInstance("OperatingSystem-a", "os"));
        Assert.False(KernelNames.IsInstance("os-a", "OperatingSystem"));
        Assert.True(KernelNames.IsInstance("OperatingSystem-a", "OperatingSystem"));
        Assert.False(KernelNames.IsInstance("OperatingSystem-front", "OperatingSystem"));
        Assert.Equal("os", KernelNames.RoleOf("os"));
        Assert.Equal("os", KernelNames.RoleOf("os-a"));
        Assert.Equal("OperatingSystem", KernelNames.RoleOf("OperatingSystem-a"));
        Assert.Equal(["os-a", "os-b"], IntoChat.Aspire.Deployment.AspireCliClusterHost.Silos(["os-a", "os-gateway", "os-b", "ai"]));
    }

    [Fact]
    public void AgentDevSlotsCandidateHostExposesContainerResourceLimits()
    {
        Assert.Equal("2g", AgentDevSlotsCandidateHost.CandidateMemoryLimit);
        Assert.Equal("2", AgentDevSlotsCandidateHost.CandidateCpuLimit);
    }

    [Fact]
    public async Task AgentDevSlotsCandidateHostEnforcesMemoryAndCpuCapsAndCanaryRollback()
    {
        var runner = new RecordingCandidateProcessRunner();
        using var http = new HttpClient(new AlwaysHealthyHttpMessageHandler());
        var config = new global::Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var tempWorkdir = Path.Combine(Path.GetTempPath(), "intochat-aspire-facts-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempWorkdir);
        try
        {
            await using var pool = new CandidateSlotLeasePool(
                new CandidateSlotPoolOptions { MaxSlots = 2, BasePort = 6600, EnableWarmSlotReuse = false },
                isPortInUse: _ => false);
            await using var host = new AgentDevSlotsCandidateHost(
                runner,
                config,
                pool,
                _ => Task.FromResult(tempWorkdir),
                _ => Task.FromResult(new CandidateSecrets(new Dictionary<string, string>())),
                http,
                new CandidateSlotPoolOptions { MaxSlots = 2, BasePort = 6600, EnableWarmSlotReuse = false },
                dependenciesReady: (_, _) => Task.CompletedTask);

            var running = await host.Run("a1b2c3d", TestContext.Current.CancellationToken);
            Assert.Equal("a1b2c3d", running.Sha);
            Assert.Equal("devslot-slot-00-candidate-a1b2c3d", running.Container);

            var osRun = Assert.Single(runner.Calls, c => c.File == "docker" && c.Args.Contains("devslot-slot-00-candidate-a1b2c3d") && c.Args.Contains("--hostname"));
            Assert.Contains("--memory", osRun.Args);
            Assert.Contains("2g", osRun.Args);
            Assert.Contains("--cpus", osRun.Args);
            Assert.Contains("2", osRun.Args);

            Assert.NotNull(running.Endpoints.Mcp);
            Assert.Equal(running.Endpoints.Mcp, running.Endpoints.Ui);

            await host.WaitHealthy("a1b2c3d", TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            await new CandidateWorkspace(runner, _ => Task.FromResult(tempWorkdir)).Uncommit("a1b2c3d", "0123456", TestContext.Current.CancellationToken);
            Assert.Contains(runner.Calls, c => c.File == "git" && c.Args.Contains("update-ref") && c.Args.Contains(CandidateWorkspace.LiveRef) && c.Args.Contains("0123456"));

            await host.Remove("a1b2c3d", TestContext.Current.CancellationToken);
        }
        finally
        {
            if (Directory.Exists(tempWorkdir))
            {
                Directory.Delete(tempWorkdir, recursive: true);
            }
        }
    }

    private sealed record RecordedCall(string File, string[] Args);

    private sealed class RecordingCandidateProcessRunner : IProcessRunner
    {
        public List<RecordedCall> Calls { get; } = [];

        public Task<HostProcessResult> RunAsync(string file, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
        {
            Calls.Add(new RecordedCall(file, args));
            if (file == "docker" && args is ["inspect", "-f", "{{.State.Running}}", _])
            {
                return Task.FromResult(new HostProcessResult(0, "true\n", ""));
            }
            if (file == "dotnet" && args.Contains("-getProperty:ContainerBaseImage"))
            {
                return Task.FromResult(new HostProcessResult(0, "mcr.microsoft.com/dotnet/aspnet:10.0", ""));
            }
            if (file == "git" && args.Contains("rev-parse"))
            {
                return Task.FromResult(new HostProcessResult(0, "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4\n", ""));
            }
            return Task.FromResult(new HostProcessResult(0, "", ""));
        }

        public int Detach(string file, string[] args, string workingDirectory) => 1;
    }

    private sealed class AlwaysHealthyHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
