using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Modules.Apps;

public sealed class AppsModuleOnTestOS : ModuleOnTestOSFacts<AppsModule>
{
    [Fact]
    public async Task PortableBrainArchiveRoundTripsSettingsProfileAndUnitsThroughJson()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        await using var sourceOs = TestOS.Local();
        sourceOs.Register<UserSettingsNeuron>();
        sourceOs.Register<ProfileNeuron>();
        sourceOs.Register<InMemoryBehaviorHost>();

        var srcSettings = sourceOs.Get<IUserSettings>(new NeuronId(new BrainId("local"), "os.settings", "settings"));
        var srcProfile = sourceOs.Get<IProfile>(new NeuronId(new BrainId("local"), "os.profile", "profile"));
        var srcHost = sourceOs.Get<IBehaviorHost>(new NeuronId(new BrainId("local"), "behavior.host", IBehaviorHost.DefaultKey));

        var ct = TestContext.Current.CancellationToken;
        await srcSettings.SetProfile("Ada", "dark", "gpt-5.4");
        await srcSettings.SetVariable("ino.smart", "on");
        await srcProfile.UpdateProfile("ada", "Ada Lovelace", "Analytical Engine", ["creator"]);
        const string code = "// unit code";
        await srcHost.Mount("watch.web", code, InMemoryBehaviorHost.Sha256Of(code), ct: ct);

        var exported = await PortableBrainArchive.ExportAsync("local", srcSettings, srcProfile, srcHost);
        var json = PortableBrainArchive.ToJson(exported);
        var parsed = PortableBrainArchive.FromJson(json);

        await using var destOs = TestOS.Local();
        destOs.Register<UserSettingsNeuron>();
        destOs.Register<ProfileNeuron>();
        destOs.Register<InMemoryBehaviorHost>();

        var dstSettings = destOs.Get<IUserSettings>(new NeuronId(new BrainId("local"), "os.settings", "settings"));
        var dstProfile = destOs.Get<IProfile>(new NeuronId(new BrainId("local"), "os.profile", "profile"));
        var dstHost = destOs.Get<IBehaviorHost>(new NeuronId(new BrainId("local"), "behavior.host", IBehaviorHost.DefaultKey));

        await PortableBrainArchive.ImportAsync(parsed, dstSettings, dstProfile, dstHost);

        var restoredSettings = await dstSettings.Read();
        Assert.Equal("Ada", restoredSettings.DisplayName);
        Assert.Equal("gpt-5.4", restoredSettings.DefaultModel);
        Assert.Contains(restoredSettings.Variables, v => v.Key == "ino.smart" && v.Value == "on");

        var restoredProfile = await dstProfile.Read();
        Assert.Equal("ada", restoredProfile.Handle);

        var mounted = await dstHost.ListMounted(ct);
        Assert.Contains(mounted, m => m.ScriptId == "watch.web" && m.Sha256 == InMemoryBehaviorHost.Sha256Of(code) && m.CSharpSource == code);
    }

    [Neuron("behavior.host")]
    private sealed class InMemoryBehaviorHost : Neuron, IBehaviorHost
    {
        private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);

        public Dictionary<string, string> Sources => _sources;

        public static string Sha256Of(string source)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

        public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
            => Task.FromResult(new BehaviorCapabilities(scriptId, Sha256Of(csharpSource), [], [], [], true, []));

        public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
        {
            _sources[scriptId] = csharpSource;
            var manifest = new BehaviorScriptManifest(scriptId, Sha256Of(csharpSource), [], [], BehaviorMountStatus.Mounted, [], experienceId, CSharpSource: csharpSource);
            return Task.FromResult(new BehaviorMountResult(true, manifest, []));
        }

        public Task<bool> Unmount(string scriptId, CancellationToken ct = default)
            => Task.FromResult(_sources.Remove(scriptId));

        public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
            => Task.FromResult(_sources.Select(kv => new BehaviorScriptManifest(kv.Key, Sha256Of(kv.Value), [], [], BehaviorMountStatus.Mounted, [], CSharpSource: kv.Value)).ToArray());
    }
}
