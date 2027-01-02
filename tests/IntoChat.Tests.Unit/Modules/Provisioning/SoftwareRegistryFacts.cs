using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Modules.Provisioning;

public sealed class SoftwareRegistryFacts
{
    [Fact]
    public void DiscoversPackagesAndHonorsDisabledOverrides()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "intochat-sw-reg-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var chatDir = Path.Combine(tempRoot, "intochat", "chat");
            var callsDir = Path.Combine(tempRoot, "intochat", "calls");
            Directory.CreateDirectory(chatDir);
            Directory.CreateDirectory(callsDir);

            File.WriteAllText(
                Path.Combine(chatDir, SoftwareCatalog.ManifestFileName),
                SoftwareManifestCodec.SerializeDescriptor(new SoftwareDescriptor(new SoftwareId("intochat", "chat"), "1.0.0")));
            File.WriteAllText(
                Path.Combine(callsDir, SoftwareCatalog.ManifestFileName),
                SoftwareManifestCodec.SerializeDescriptor(new SoftwareDescriptor(new SoftwareId("intochat", "calls"), "1.0.0")));

            var overrides = new Dictionary<SoftwareId, SoftwareOverride>
            {
                [new SoftwareId("intochat", "calls")] = new(new SoftwareId("intochat", "calls"), Enabled: false),
            };

            var registry = new SoftwareRegistry(
                Options.Create(new SoftwareRegistryOptions { SoftwareRoot = tempRoot }),
                IntoChat.Testing.TestSovereignHome.Temporary(),
                overrides);

            Assert.True(registry.IsEnabled(new SoftwareId("intochat", "chat")));
            Assert.False(registry.IsEnabled(new SoftwareId("intochat", "calls")));
            Assert.NotNull(registry.Find(new SoftwareId("intochat", "chat")));
            Assert.Null(registry.Find(new SoftwareId("intochat", "calls")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }
}
