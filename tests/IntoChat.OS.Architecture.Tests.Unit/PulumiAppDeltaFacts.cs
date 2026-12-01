using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Install;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Per-app install inputs (InstallConfig.Apps) reach the synthesized stack: env deltas win over the derived variables,
// live SNI domains are owned by the stack, and a "${" in a delta stays literal. An install without apps synthesizes
// exactly what it did before apps existed (Golden/pulumi-no-apps.yaml was generated from the code before the change).
// Regenerate the goldens after an intended change with:
//   UPDATE_DEPLOY=1 dotnet test --project tests/IntoChat.OS.Architecture.Tests.Unit -- --filter-class *PulumiAppDeltaFacts
public sealed partial class PulumiAppDeltaFacts
{
    private const string NoAppsGolden = "Golden/pulumi-no-apps.yaml";
    private const string AppsGolden = "Golden/pulumi-apps.yaml";
    private const string Os = "container-app-intochat-test-os";
    private const string Cloud = "container-app-intochat-test-cloud";
    private const string Sandbox = "container-app-intochat-test-sandbox";
    private const string PublicOrigin = "IntoChatOS__Connections__PublicOrigin";
    private const string CertificatePrefix = "/subscriptions/2a985480-6bb9-44ff-959d-edd5efe2cdb2/resourceGroups/intochat-test/providers/Microsoft.App/managedEnvironments/intochat-test-env/managedCertificates/";
    private const string IgnoreCustomDomains = "      ignoreChanges:\n        - configuration.ingress.customDomains\n";

    [GeneratedRegex(@"^  ([a-z0-9][a-z0-9-]*):$", RegexOptions.Multiline)]
    private static partial Regex ResourceHeader();

    [GeneratedRegex(@"^      triggers: \[""([0-9a-f]{64})""\]$", RegexOptions.Multiline)]
    private static partial Regex Trigger();

    [Fact]
    public void AnInstallWithoutAppsSynthesizesTheGoldenStack()
    {
        AssertGolden(NoAppsGolden, Synthesize(Config()).PulumiYaml);
        var empty = Config() with { Apps = new() { ["os"] = new AppDeltaConfig(), ["cloud"] = new AppDeltaConfig() } };
        Assert.Equal(Synthesize(Config()).PulumiYaml, Synthesize(empty).PulumiYaml);
    }

    [Fact]
    public void AnInstallWithAppsSynthesizesTheGoldenAppResourcesAndLeavesTheRestAlone()
    {
        var before = Resources(Synthesize(Config()).PulumiYaml);
        var after = Resources(Synthesize(WithApps()).PulumiYaml);
        string[] changed = [Os + "-stop", Os, Os + "-start", Cloud + "-stop", Cloud, Cloud + "-start"];

        AssertGolden(AppsGolden, string.Concat(changed.Select(name => after[name])));
        Assert.Equal(before.Keys, after.Keys);
        foreach (var (name, block) in before.Where(pair => !changed.Contains(pair.Key)))
        {
            Assert.True(string.Equals(block, after[name], StringComparison.Ordinal), $"Resource '{name}' changed although no app input names it.");
        }
    }

    [Fact]
    public void AnAppWithDomainsOwnsThemAndOnlyThenStopsIgnoringThem()
    {
        var resources = Resources(Synthesize(WithApps()).PulumiYaml);

        Assert.Contains(
            "          customDomains:\n            - name: \"os.test.intochat.io\"\n              bindingType: \"SniEnabled\"\n              certificateId: \"" + CertificatePrefix + "os-cert\"\n",
            resources[Os],
            StringComparison.Ordinal);
        Assert.Contains("            - name: \"cloud.test.intochat.io\"\n", resources[Cloud], StringComparison.Ordinal);
        Assert.Contains("            - name: \"www.cloud.test.intochat.io\"\n", resources[Cloud], StringComparison.Ordinal);
        Assert.DoesNotContain("ignoreChanges", resources[Os], StringComparison.Ordinal);
        Assert.DoesNotContain("ignoreChanges", resources[Cloud], StringComparison.Ordinal);
        Assert.Contains(IgnoreCustomDomains, resources[Sandbox], StringComparison.Ordinal);
        foreach (var name in new[] { Os, Cloud, Sandbox })
        {
            var block = Resources(Synthesize(Config()).PulumiYaml)[name];
            Assert.Contains(IgnoreCustomDomains, block, StringComparison.Ordinal);
            Assert.DoesNotContain("customDomains:\n", block, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnEnvDeltaWinsOverTheDerivedVariablesOnlyForItsApp()
    {
        var plan = Synthesize(WithApps());
        var resources = Resources(plan.PulumiYaml);

        Assert.Single(Regex.Matches(resources[Os], $"- name: \"{PublicOrigin}\"\n"));
        Assert.Contains($"- name: \"{PublicOrigin}\"\n                value: \"https://os.delta.example\"\n", resources[Os], StringComparison.Ordinal);
        Assert.Contains($"- name: \"{PublicOrigin}\"\n                value: \"https://cloud.delta.example\"\n", resources[Cloud], StringComparison.Ordinal);
        Assert.Contains("- name: \"OsOnly\"\n", resources[Os], StringComparison.Ordinal);
        Assert.DoesNotContain("OsOnly", resources[Cloud], StringComparison.Ordinal);
        Assert.DoesNotContain("OsOnly", resources[Sandbox], StringComparison.Ordinal);
        Assert.Equal("https://os.delta.example", plan.OsApp.Variables[PublicOrigin]);
        Assert.NotEqual("https://os.delta.example", Synthesize(Config()).OsApp.Variables[PublicOrigin]);
    }

    [Fact]
    public void ADollarInAnEnvDeltaStaysLiteral()
    {
        var os = Resources(Synthesize(WithApps()).PulumiYaml)[Os];

        Assert.Contains("- name: \"OsOnly\"\n                value: \"run $${HOME} and $${_x:-none} and $$$${already} costs $$5\"\n", os, StringComparison.Ordinal);
        Assert.Contains("value: \"${identity-intochat-test-id.clientId}\"\n", os, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyATemplateChangeMovesTheStopAndStartTrigger()
    {
        var baseline = Triggers(Synthesize(Config()).PulumiYaml);
        var domainsOnly = Config() with
        {
            Apps = new() { ["os"] = new AppDeltaConfig { CustomDomains = [Domain("os.test.intochat.io", "os-cert")] } },
        };
        var envOnly = Config() with
        {
            Apps = new() { ["os"] = new AppDeltaConfig { Env = new() { ["OsOnly"] = "1" } } },
        };

        Assert.Equal(baseline, Triggers(Synthesize(domainsOnly).PulumiYaml));
        var moved = Triggers(Synthesize(envOnly).PulumiYaml);
        Assert.NotEqual(baseline[Os], moved[Os]);
        Assert.Equal(baseline[Cloud], moved[Cloud]);
    }

    [Fact]
    public void TheAppsConfigParsesFromInstallJson()
    {
        var config = InstallConfig.Parse("""
            {
              "subscription": "2a985480-6bb9-44ff-959d-edd5efe2cdb2", "location": "polandcentral", "prefix": "intochat", "env": "test",
              "osImage": "acrintochattest.azurecr.io/os:1",
              "apps": {
                "OS": {
                  "env": { "Feature__On": "true" },
                  "customDomains": [ { "name": "os.test.intochat.io", "certificateId": "/subscriptions/2a985480-6bb9-44ff-959d-edd5efe2cdb2/resourceGroups/intochat-test/providers/Microsoft.App/managedEnvironments/intochat-test-env/managedCertificates/os-cert" } ]
                }
              }
            }
            """);

        var os = InstallPlan.OsApp(config, new Dictionary<string, string>(), []);
        Assert.Equal("true", os.Variables["Feature__On"]);
        var domain = Assert.Single(os.Ingress.CustomDomains);
        Assert.Equal(("os.test.intochat.io", "SniEnabled"), (domain.Name, domain.BindingType));
        Assert.Empty(InstallPlan.OsApp(Config(), new Dictionary<string, string>(), []).Ingress.CustomDomains);
    }

    public static TheoryData<string> RefusedApps => new()
    {
        "unknown-role", "bad-env-name", "bad-host", "duplicate-host", "bad-certificate", "not-sni", "cloud-without-image", "shadows-secret",
    };

    [Theory]
    [MemberData(nameof(RefusedApps))]
    public void InvalidAppsAreRefused(string refusal)
    {
        var good = Domain("os.test.intochat.io", "os-cert");
        Dictionary<string, AppDeltaConfig> apps = refusal switch
        {
            "unknown-role" => new() { ["sandbox"] = new AppDeltaConfig() },
            "bad-env-name" => new() { ["os"] = new AppDeltaConfig { Env = new() { ["has space"] = "x" } } },
            "bad-host" => new() { ["os"] = new AppDeltaConfig { CustomDomains = [good with { Name = "not a host" }] } },
            "duplicate-host" => new() { ["os"] = new AppDeltaConfig { CustomDomains = [good, good] } },
            "bad-certificate" => new() { ["os"] = new AppDeltaConfig { CustomDomains = [good with { CertificateId = "os-cert" }] } },
            "not-sni" => new() { ["os"] = new AppDeltaConfig { CustomDomains = [good with { BindingType = "Disabled" }] } },
            "cloud-without-image" => new() { ["cloud"] = new AppDeltaConfig() },
            "shadows-secret" => new() { ["os"] = new AppDeltaConfig { Env = new() { [IntoChatOSNames.MasterKeyEnvironmentVariable] = "x" } } },
            _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
        };
        var config = (refusal == "cloud-without-image" ? Config() with { CloudImage = "" } : Config()) with { Apps = apps };

        Assert.Throws<InvalidOperationException>(() => Synthesize(config));
    }

    internal static InstallConfig Config()
        => InstallConfig.Universal(
            env: "test",
            subscription: "2a985480-6bb9-44ff-959d-edd5efe2cdb2",
            location: "polandcentral",
            includeCloudApp: true,
            includeSandboxApp: true,
            includeDevSlotJob: true);

    internal static PulumiStackPlan Synthesize(InstallConfig config)
        => PulumiStackSynthesizer.Synthesize(config, OperatingSystemModules.Modules, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [InstallPlan.MasterKeySecret] = "sentinel-master-key",
            [InstallPlan.PostgresPasswordSecret] = "sentinel-postgres-admin-password",
            [InstallPlan.SandboxEnrollKeySecret] = "sentinel-sandbox-enroll-key",
        }, time: GoldenMonth);

    // Golden stacks are synthesized in one fixed month, so the budget start and webhook expiry do not change with the calendar.
    internal static readonly TimeProvider GoldenMonth = new FixedClock(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    internal static void AssertGolden(string relative, string actual)
    {
        var path = Path.Combine(Repository.Root, "tests", "IntoChat.OS.Architecture.Tests.Unit", relative.Replace('/', Path.DirectorySeparatorChar));
        if (Environment.GetEnvironmentVariable("UPDATE_DEPLOY") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual, new UTF8Encoding(false));
        }
        Assert.True(File.Exists(path), $"{relative} must exist.");
        Assert.True(
            string.Equals(File.ReadAllText(path), actual, StringComparison.Ordinal),
            $"{relative} is stale against PulumiStackSynthesizer. Fix with: UPDATE_DEPLOY=1 dotnet test --project tests/IntoChat.OS.Architecture.Tests.Unit -- --filter-class *PulumiAppDeltaFacts");
    }

    private static InstallConfig WithApps() => Config() with
    {
        Apps = new(StringComparer.OrdinalIgnoreCase)
        {
            ["os"] = new AppDeltaConfig
            {
                Env = new()
                {
                    [PublicOrigin] = "https://os.delta.example",
                    ["OsOnly"] = "run ${HOME} and ${_x:-none} and $${already} costs $5",
                },
                CustomDomains = [Domain("os.test.intochat.io", "os-cert")],
            },
            ["cloud"] = new AppDeltaConfig
            {
                Env = new() { [PublicOrigin] = "https://cloud.delta.example" },
                CustomDomains = [Domain("cloud.test.intochat.io", "cloud-cert"), Domain("www.cloud.test.intochat.io", "www-cert")],
            },
        },
    };

    private static CustomDomainConfig Domain(string name, string certificate)
        => new() { Name = name, CertificateId = CertificatePrefix + certificate };

    private static Dictionary<string, string> Resources(string yaml)
    {
        var start = yaml.IndexOf("\nresources:\n", StringComparison.Ordinal) + 1;
        var end = yaml.IndexOf("\noutputs:\n", start, StringComparison.Ordinal);
        var section = end < 0 ? yaml[start..] : yaml[start..(end + 1)];
        var headers = ResourceHeader().Matches(section);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < headers.Count; i++)
        {
            var to = i + 1 < headers.Count ? headers[i + 1].Index : section.Length;
            result.Add(headers[i].Groups[1].Value, section[headers[i].Index..to]);
        }
        return result;
    }

    private static Dictionary<string, string> Triggers(string yaml)
    {
        var resources = Resources(yaml);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Os] = Assert.Single(Trigger().Matches(resources[Os + "-stop"])).Groups[1].Value,
            [Cloud] = Assert.Single(Trigger().Matches(resources[Cloud + "-stop"])).Groups[1].Value,
        };
    }
}
