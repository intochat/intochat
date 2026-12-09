using IntoChat.OS.Modules.Flutter;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

public sealed class FlutterUiFacts
{
    [Fact]
    public void TheContractIsNeuronAddressedAndHasTheWorkbenchKey()
    {
        Assert.Equal("flutter/ui", IFlutter.DefaultKey);
        var alias = typeof(IFlutter).GetCustomAttributes(typeof(DigitalBrain.Contracts.NeuronAliasAttribute), false)
            .Cast<DigitalBrain.Contracts.NeuronAliasAttribute>().Single();
        Assert.Equal("flutter.ui", alias.Alias);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void AnUnconfiguredVmServiceNamesTheSetting(string? configured)
    {
        var error = Assert.Throws<InvalidOperationException>(() => FlutterVmClient.ResolveEndpoint(configured));
        Assert.Contains(FlutterVmClient.SettingKey, error.Message, StringComparison.Ordinal);
        Assert.Contains(FlutterVmClient.SettingEnvironment, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://127.0.0.1:54722", "ws://127.0.0.1:54722/ws")]
    [InlineData("https://127.0.0.1:54722", "wss://127.0.0.1:54722/ws")]
    [InlineData("http://127.0.0.1:8181/auth/", "ws://127.0.0.1:8181/auth/ws")]
    [InlineData("ws://127.0.0.1:8181/ws", "ws://127.0.0.1:8181/ws")]
    public void VmServiceUrisBecomeWebSocketUris(string configured, string expected)
    {
        Assert.Equal(new Uri(expected), FlutterVmClient.ResolveEndpoint(configured));
    }

    [Fact]
    public async Task WidgetTreeWithoutAConfiguredAppThrowsTheActionableSettingError()
    {
        var neuron = new FlutterUiNeuron(Options.Create(new FlutterModuleOptions()));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => neuron.WidgetTree(summaryOnly: true, TestContext.Current.CancellationToken));
        Assert.Contains(FlutterVmClient.SettingKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HotReloadWithoutAConfiguredAppAlsoThrowsInsteadOfPretending()
    {
        var neuron = new FlutterUiNeuron(Options.Create(new FlutterModuleOptions()));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => neuron.HotReload(TestContext.Current.CancellationToken));
        Assert.Contains(FlutterVmClient.SettingKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeepWidgetTreeFramesParseBeyondTheDefaultDepth()
    {
        // The live inspector tree is routinely deeper than System.Text.Json's default 64 levels.
        var json = string.Concat(Enumerable.Repeat("{\"child\":", 100)) + "1" + new string('}', 100);
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        using var document = await FlutterVmClient.ParseFrameAsync(stream, TestContext.Current.CancellationToken);
        Assert.Equal(System.Text.Json.JsonValueKind.Object, document.RootElement.ValueKind);
    }
}
