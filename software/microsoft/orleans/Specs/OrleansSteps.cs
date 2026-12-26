using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Software.Orleans.Time;
using Reqnroll;
using Xunit;

namespace Microsoft.Software.Orleans.Specs;

[Binding]
public sealed class OrleansSteps
{
    private SoftwareDescriptor? _descriptor;
    private IConfigurationSection? _section;
    private OrleansOptions? _options;
    private ValidateOptionsResult? _validationResult;
    private ActivationTimer? _timer;
    private DurableReminder? _reminder;
    private Exception? _caught;

    [Given("the Orleans software package descriptor")]
    public void GivenDescriptor() => _descriptor = OrleansSoftware.Descriptor;

    [Then("the package id is {string}")]
    public void ThenPackageIdIs(string expected)
    {
        Assert.NotNull(_descriptor);
        Assert.Equal(expected, _descriptor!.Id.ToString());
    }

    [Then("the descriptor declares neuron types including {string} and {string}")]
    public void ThenDescriptorDeclaresNeuronTypes(string first, string second)
    {
        Assert.NotNull(_descriptor);
        var names = _descriptor!.NeuronTypes.Select(static t => t.Name).ToArray();
        Assert.Contains(first, names);
        Assert.Contains(second, names);
    }

    [Given("Orleans configuration with ClusterId {string} and SiloPort {int}")]
    public void GivenOrleansConfiguration(string clusterId, int siloPort)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{SoftwareConfiguration.Section(OrleansSoftware.Descriptor.Id)}:ClusterId"] = clusterId,
                [$"{SoftwareConfiguration.Section(OrleansSoftware.Descriptor.Id)}:SiloPort"] = siloPort.ToString(),
            })
            .Build();
        _section = config.GetSection(SoftwareConfiguration.Section(OrleansSoftware.Descriptor.Id));
    }

    [When("OrleansOptions are bound and validated")]
    public void WhenOrleansOptionsBoundAndValidated()
    {
        _options = new OrleansOptions();
        OrleansSoftware.BindOptions(_options, _section!);
        _validationResult = new OrleansOptionsValidator().Validate(Options.DefaultName, _options);
    }

    [Then("the bound ClusterId is {string} and SiloPort is {int}")]
    public void ThenBoundOptionsAre(string expectedClusterId, int expectedSiloPort)
    {
        Assert.NotNull(_options);
        Assert.Equal(expectedClusterId, _options!.ClusterId);
        Assert.Equal(expectedSiloPort, _options.SiloPort);
    }

    [Then("options validation succeeds")]
    public void ThenOptionsValidationSucceeds() => Assert.True(_validationResult!.Succeeded);

    [Then("options validation fails")]
    public void ThenOptionsValidationFails() => Assert.True(_validationResult!.Failed);

    [Given("an ActivationTimer with minimum period {int} ms")]
    public void GivenActivationTimer(int minMs)
        => _timer = new ActivationTimer(Options.Create(new TimeModuleOptions { MinimumTimerPeriod = TimeSpan.FromMilliseconds(minMs) }));

    [When("I start the timer with due time {int} ms and no period")]
    public async Task WhenStartOneShotTimer(int dueMs)
    {
        _caught = null;
        await _timer!.Start(TimeSpan.FromMilliseconds(dueMs), period: null);
    }

    [When("I stop the timer")]
    public Task WhenStopTimer() => _timer!.Stop();

    [Then("no schedule validation error occurred")]
    public void ThenNoError() => Assert.Null(_caught);

    [When("I attempt to start the timer with due time {int} ms and period {int} ms")]
    public async Task WhenAttemptStartTimer(int dueMs, int periodMs)
    {
        _caught = await Record.ExceptionAsync(() => _timer!.Start(TimeSpan.FromMilliseconds(dueMs), TimeSpan.FromMilliseconds(periodMs)));
    }

    [Given("a DurableReminder instance")]
    public void GivenDurableReminder() => _reminder = new DurableReminder();

    [When("I attempt to start the reminder with due time {int} ms and period {int} ms")]
    public async Task WhenAttemptStartReminder(int dueMs, int periodMs)
    {
        _caught = await Record.ExceptionAsync(() => _reminder!.Start(TimeSpan.FromMilliseconds(dueMs), TimeSpan.FromMilliseconds(periodMs)));
    }

    [Then("an ArgumentOutOfRangeException is thrown")]
    public void ThenArgumentOutOfRangeThrown() => Assert.IsType<ArgumentOutOfRangeException>(_caught);

    [Given("an empty OrleansRequestContextStore")]
    public void GivenEmptyRequestContextStore() => RequestContext.Clear();

    [When("I set ambient key {string} to {string}")]
    public void WhenSetAmbientKey(string key, string value) => OrleansRequestContextStore.Instance.Set(key, value);

    [When("I clear ambient key {string}")]
    public void WhenClearAmbientKey(string key) => OrleansRequestContextStore.Instance.Set(key, null);

    [Then("reading ambient key {string} returns {string}")]
    public void ThenReadingAmbientKeyReturns(string key, string expected)
        => Assert.Equal(expected, OrleansRequestContextStore.Instance.Get(key));

    [Then("reading ambient key {string} returns null")]
    public void ThenReadingAmbientKeyReturnsNull(string key)
        => Assert.Null(OrleansRequestContextStore.Instance.Get(key));
}
