using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Install;

namespace IntoChat.OS.Architecture.Tests.Unit;

// deploy/Pulumi.yaml is the declarative Pulumi program of the test stack (DEPLOY_ENV=test only), parameterized by
// deploy/Pulumi.test.yaml (image digests from release-manifest.json) and secret stack config. While
// PulumiStackSynthesizer still exists (OWED.md), these facts prove the file renders to exactly what the synthesizer
// produces for the test environment. Regenerate after an intended change with:
//   UPDATE_DEPLOY=1 dotnet test --project tests/IntoChat.OS.Architecture.Tests.Unit -- --filter-class *DeclarativeTestStackFacts
public sealed partial class DeclarativeTestStackFacts
{
    private const string Subscription = "2a985480-6bb9-44ff-959d-edd5efe2cdb2";
    private const string Location = "polandcentral";
    private const string ProgramPath = "deploy/Pulumi.yaml";
    private const string StackConfigPath = "deploy/Pulumi.test.yaml";

    // Secret stack config values are never committed. The facts render with sentinels that cannot occur in the stack.
    private static readonly (string Key, string VaultSecret, string Sentinel)[] SecretConfig =
    [
        ("masterKey", InstallPlan.MasterKeySecret, "sentinel-master-key-6f1d2c"),
        ("postgresAdminPassword", InstallPlan.PostgresPasswordSecret, "sentinel-postgres-admin-password-9b4e7a"),
        ("sandboxEnrollKey", InstallPlan.SandboxEnrollKeySecret, "sentinel-sandbox-enroll-key-3c8f05"),
    ];

    [GeneratedRegex(@"^  ([a-z0-9][a-z0-9-]*):$", RegexOptions.Multiline)]
    private static partial Regex ResourceHeaderRegex();

    [GeneratedRegex(@"^\s+maxReplicas: (\d+)$", RegexOptions.Multiline)]
    private static partial Regex MaxReplicasRegex();

    [Fact]
    public void TheDeclarativeTestStackIsWhatTheSynthesizerProducesForTest()
    {
        var synthesized = Synthesized();
        var expected = Declarative(synthesized);
        var path = Path.Combine(Repository.Root, ProgramPath.Replace('/', Path.DirectorySeparatorChar));

        if (Environment.GetEnvironmentVariable("UPDATE_DEPLOY") == "1")
        {
            File.WriteAllText(path, expected, new UTF8Encoding(false));
        }

        Assert.True(File.Exists(path), $"{ProgramPath} must exist.");
        Assert.False(File.ReadAllBytes(path).Contains((byte)'\r'), $"{ProgramPath} must use LF line endings.");
        var onDisk = File.ReadAllText(path);
        Assert.True(
            string.Equals(expected, onDisk, StringComparison.Ordinal),
            $"{ProgramPath} is stale against PulumiStackSynthesizer for the test environment. Fix with: UPDATE_DEPLOY=1 dotnet test --project tests/IntoChat.OS.Architecture.Tests.Unit -- --filter-class *DeclarativeTestStackFacts");

        // Rendering the file with its stack config gives back the synthesized stack resource for resource.
        var rendered = Render(onDisk, StackImages());
        var synthesizedResources = Resources(Normalize(synthesized.PulumiYaml));
        var renderedResources = Resources(Normalize(rendered));
        Assert.Equal(synthesizedResources.Keys, renderedResources.Keys);
        foreach (var (name, block) in synthesizedResources)
        {
            Assert.True(string.Equals(block, renderedResources[name], StringComparison.Ordinal), $"Resource '{name}' differs from the synthesizer.");
        }
        Assert.Equal(Normalize(synthesized.PulumiYaml), Normalize(rendered));
    }

    [Fact]
    public void TheDeclarativeTestStackKeepsEveryCostGuardrail()
    {
        var program = File.ReadAllText(Path.Combine(Repository.Root, ProgramPath.Replace('/', Path.DirectorySeparatorChar)));
        var resources = Resources(program);

        Assert.DoesNotContain(resources.Values, static block => block.Contains("azure-native:app:SessionPool", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("consumption-budget-intochat-test-hard-cap-185eur", resources.Keys);
        Assert.Contains("amount: 185", resources["consumption-budget-intochat-test-hard-cap-185eur"], StringComparison.Ordinal);
        Assert.Contains("automation-runbook-stop-intochatcostbreaker", resources.Keys);
        Assert.Contains("policy-assign-intochat-test-deny-aca-session-pools", resources.Keys);
        Assert.Contains("policy-assign-intochat-test-deny-aca-dedicated-and-runaway-scale", resources.Keys);
        Assert.Contains("policy-assign-intochat-test-deny-expensive-compute-and-db-skus", resources.Keys);
        Assert.Contains("      workspaceCapping:\n        dailyQuotaGb: 0.2\n", resources["log-workspace-intochat-test-log"], StringComparison.Ordinal);
        Assert.Contains("type: azure-native:app:Job", resources["container-apps-job-intochat-test-devslot"], StringComparison.Ordinal);
        Assert.Contains("tier: \"Burstable\"", resources["postgres-intochat-test-pg"], StringComparison.Ordinal);
        Assert.All(MaxReplicasRegex().Matches(program), match => Assert.InRange(int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 0, 2));

        // Test only: the one stack config is Pulumi.test.yaml, and nothing in deploy/ names a prod stack.
        var stackConfigs = Directory.GetFiles(Path.Combine(Repository.Root, "deploy"), "Pulumi.*.yaml").Select(Path.GetFileName).ToArray();
        Assert.Equal(["Pulumi.test.yaml"], stackConfigs);
        foreach (var file in Directory.GetFiles(Path.Combine(Repository.Root, "deploy"), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("intochat-prod", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void TheTestStackConfigNamesEveryPlainConfigKeyAndNoSecret()
    {
        var stackConfig = File.ReadAllText(Path.Combine(Repository.Root, StackConfigPath.Replace('/', Path.DirectorySeparatorChar)));
        var images = StackImages();

        Assert.Contains($"  azure-native:subscriptionId: \"{Subscription}\"\n", stackConfig, StringComparison.Ordinal);
        Assert.Contains($"  azure-native:location: \"{Location}\"\n", stackConfig, StringComparison.Ordinal);
        Assert.Equal(["devSlotImage", "osImage", "sandboxImage"], images.Keys.Order(StringComparer.Ordinal));
        Assert.All(images.Values, image => Assert.StartsWith("acrintochattest.azurecr.io/", image, StringComparison.Ordinal));
        foreach (var (key, _, _) in SecretConfig)
        {
            Assert.DoesNotContain(key, stackConfig, StringComparison.Ordinal);
        }
    }

    private static PulumiStackPlan Synthesized()
    {
        var images = StackImages();
        var config = InstallConfig.Universal(
            env: "test",
            subscription: Subscription,
            location: Location,
            includeSandboxApp: true,
            includeDevSlotJob: true);
        config = config with
        {
            OsImage = images["osImage"],
            SandboxImage = images["sandboxImage"],
            DevSlotJob = config.DevSlotJob with { Image = images["devSlotImage"] },
        };
        var secrets = SecretConfig.ToDictionary(s => s.VaultSecret, s => s.Sentinel, StringComparer.Ordinal);
        return PulumiStackSynthesizer.Synthesize(config, OperatingSystemModules.Modules, secrets, time: PulumiAppDeltaFacts.GoldenMonth);
    }

    // Turns the synthesized test stack into the declarative program: images and secrets become stack config,
    // and the stop/start handover of the single-silo app also triggers on the image.
    private static string Declarative(PulumiStackPlan plan)
    {
        var yaml = plan.PulumiYaml;
        var images = StackImages();
        foreach (var (key, image) in images)
        {
            yaml = yaml.Replace(Quote(image), $"\"${{{key}}}\"", StringComparison.Ordinal);
        }
        foreach (var (key, _, sentinel) in SecretConfig)
        {
            yaml = yaml.Replace(sentinel, $"${{{key}}}", StringComparison.Ordinal);
        }
        foreach (var (key, _) in images)
        {
            Assert.DoesNotContain(images[key], yaml, StringComparison.Ordinal);
        }
        foreach (var (_, _, sentinel) in SecretConfig)
        {
            Assert.DoesNotContain(sentinel, yaml, StringComparison.Ordinal);
        }

        var lines = yaml.Split('\n').ToList();
        var current = "";
        for (var i = 0; i < lines.Count; i++)
        {
            var header = ResourceHeaderRegex().Match(lines[i]);
            if (header.Success)
            {
                current = header.Groups[1].Value;
            }
            if (lines[i].StartsWith("      triggers: [", StringComparison.Ordinal)
                && (current.EndsWith("-stop", StringComparison.Ordinal) || current.EndsWith("-start", StringComparison.Ordinal))
                && current.StartsWith("container-app-", StringComparison.Ordinal))
            {
                lines[i] = lines[i].TrimEnd(']') + ", \"${osImage}\"]";
            }
        }

        var descriptionIndex = lines.FindIndex(static l => l.StartsWith("description: ", StringComparison.Ordinal));
        lines[descriptionIndex] = "description: \"IntoChat OS test stack (DEPLOY_ENV=test only). Declarative; images come from Pulumi.test.yaml, secrets from secret stack config.\"";
        lines.InsertRange(descriptionIndex + 1, ConfigBlock());
        lines.InsertRange(0,
        [
            "# WARNING: DO NOT RUN `pulumi up` FROM deploy/ AGAINST LeftTwixWand/intochat-os/test.",
            "# That stack is shared with the cloud app and deployed only by intochat/cloud's release.yml. This program has no",
            "# cloud app and no ingress overlays, so an update from here would DELETE the cloud app and its ingress. No",
            "# workflow deploys this program yet.",
            "#",
            "# The IntoChat OS test stack. Stack config: Pulumi.test.yaml (image values; use-release-manifest.sh, run by hand,",
            "# writes a release-manifest.json's digests into it) and the secret keys below (never committed; nothing sets them yet).",
            "# PulumiStackSynthesizer still renders the same stack for `intochat install`; DeclarativeTestStackFacts proves",
            "# they match. Regenerate with UPDATE_DEPLOY=1 (see the facts) until the synthesizer is removed (OWED.md).",
        ]);
        return string.Join('\n', lines);
    }

    private static IEnumerable<string> ConfigBlock()
    {
        yield return "";
        yield return "config:";
        foreach (var key in new[] { "osImage", "sandboxImage", "devSlotImage" })
        {
            yield return $"  {key}:";
            yield return "    type: string";
        }
        foreach (var (key, _, _) in SecretConfig)
        {
            yield return $"  {key}:";
            yield return "    type: string";
            yield return "    secret: true";
        }
    }

    private static string Render(string program, IReadOnlyDictionary<string, string> images)
    {
        var rendered = program;
        foreach (var (key, image) in images)
        {
            rendered = rendered.Replace($", \"${{{key}}}\"]", "]", StringComparison.Ordinal)
                .Replace($"${{{key}}}", image, StringComparison.Ordinal);
        }
        foreach (var (key, _, sentinel) in SecretConfig)
        {
            rendered = rendered.Replace($"${{{key}}}", sentinel, StringComparison.Ordinal);
        }
        return rendered;
    }

    // The header comment, description and config declarations are the only lines that are not resources or outputs.
    private static string Normalize(string yaml)
    {
        var lines = yaml.Split('\n').Where(static l => !l.StartsWith('#') && !l.StartsWith("description: ", StringComparison.Ordinal)).ToList();
        var configStart = lines.IndexOf("config:");
        if (configStart >= 0)
        {
            var end = configStart + 1;
            while (end < lines.Count && (lines[end].StartsWith(' ') || lines[end].Length == 0))
            {
                end++;
            }
            lines.RemoveRange(configStart, end - configStart);
        }
        return string.Join('\n', lines);
    }

    private static Dictionary<string, string> Resources(string yaml)
    {
        var start = yaml.IndexOf("\nresources:\n", StringComparison.Ordinal);
        var end = yaml.IndexOf("\noutputs:\n", StringComparison.Ordinal);
        var section = yaml[(start + "\nresources:\n".Length)..end];
        var headers = ResourceHeaderRegex().Matches(section);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < headers.Count; i++)
        {
            var blockEnd = i + 1 < headers.Count ? headers[i + 1].Index : section.Length;
            result.Add(headers[i].Groups[1].Value, section[headers[i].Index..blockEnd]);
        }
        return result;
    }

    private static Dictionary<string, string> StackImages()
    {
        var stackConfig = File.ReadAllText(Path.Combine(Repository.Root, StackConfigPath.Replace('/', Path.DirectorySeparatorChar)));
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in stackConfig.ReplaceLineEndings("\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("intochat-os:", StringComparison.Ordinal))
            {
                continue;
            }
            var colon = trimmed.IndexOf(':', "intochat-os:".Length);
            var key = trimmed["intochat-os:".Length..colon];
            images[key] = JsonSerializer.Deserialize<string>(trimmed[(colon + 1)..].Trim())!;
        }
        return images;
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value);
}
