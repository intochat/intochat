using System.Text.RegularExpressions;

namespace DigitalBrain.Architecture.Tests.Unit;

public sealed class OneCallerFacts
{
    private static readonly string[] OldCallerTypes =
        ["CapabilityCaller", "CapabilityCallers", "CallerKind", "TrustedEdge", "RuntimeCallerContext", "LegacyCallers", "AccessCounters"];

    private static readonly (string Call, string[] Sites)[] KernelEntries =
    [
        ("EnterKernel(",
        [
            "DigitalBrain/Access/EdgeAuthority.cs",
            "DigitalBrain.Identity.Local/Vault/LocalVaultPort.cs",
            "DigitalBrain.Testing.Silo/Conformance/Host/HostConformanceFacts.cs",
            "DigitalBrain.Testing/Simulation/Synapses/UnitScenario.cs",
        ]),
        ("EnterKernelScope(",
        [
            "DigitalBrain/Access/EdgeAuthority.cs",
            "DigitalBrain/Access/ICallerAmbient.cs",
            "DigitalBrain.Runtime.Orleans/Access/OrleansCallerAmbient.cs",
            "DigitalBrain.Testing/Simulation/TestOS/TestCallerAmbient.cs",
        ]),
        ("Caller.OfKernel(",
        [
            "DigitalBrain/Access/EdgeAuthority.cs",
            "DigitalBrain.Runtime.Orleans/Access/KernelHop.cs",
            "DigitalBrain.Runtime.Orleans/Capabilities/PlatformIdentityPorts.cs",
            "DigitalBrain.Runtime.Orleans/Hosting/OrleansInvocationSink.cs",
            "DigitalBrain.Runtime.Orleans/Synapses/OrleansInstallHooks.cs",
        ]),
    ];

    [Fact]
    public void NoOldCallerTypeExists()
    {
        var declaration = new Regex(@"\b(?:class|struct|enum|interface|record(?:\s+(?:class|struct))?|delegate\s+[\w<>?\[\],.]+)\s+(" + string.Join("|", OldCallerTypes) + @")\b");
        var found = FrameworkSources().SelectMany(path => declaration.Matches(File.ReadAllText(path)).Select(match => $"{match.Groups[1].Value} in {path}")).ToList();
        Assert.True(found.Count == 0, string.Join(", ", found));
    }

    [Fact]
    public void NoRequestStringIdentity()
    {
        var offenders = FrameworkSources().Where(path => File.ReadAllText(path).Contains("\"db.cap.", StringComparison.Ordinal)).ToList();
        Assert.True(offenders.Count == 0, string.Join(", ", offenders));
    }

    [Fact]
    public void NoInterfaceMethodTakesACaller()
    {
        var parameter = new Regex(@"\b(?:DigitalBrain\.Access\.)?Caller\??\s+\w+\s*[,)]");
        var offenders = FrameworkSources()
            .SelectMany(path => PublicInterfaceBodies(File.ReadAllText(path)).Where(body => parameter.IsMatch(body.Text)).Select(body => $"{body.Name} in {path}"))
            .ToList();
        Assert.True(offenders.Count == 0, string.Join(", ", offenders));
    }

    [Fact]
    public void EnterKernelOnlyAtAllowedSites()
    {
        var root = Repository.SourceRoot;
        foreach (var (call, sites) in KernelEntries)
        {
            var allowed = sites.Select(site => Path.GetFullPath(Path.Combine(root, site))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var offenders = FrameworkSources()
                .Where(path => File.ReadAllText(path).Contains(call, StringComparison.Ordinal))
                .Where(path => !allowed.Contains(Path.GetFullPath(path)))
                .ToList();
            Assert.True(offenders.Count == 0, $"{call}: {string.Join(", ", offenders)}");
            Assert.All(allowed, site => Assert.True(File.Exists(site), $"{site} is on the {call} allowlist but missing."));
        }
    }

    private static IEnumerable<string> FrameworkSources()
        => Repository.SourceFiles(Repository.SourceRoot, "*.cs");

    private static IEnumerable<(string Name, string Text)> PublicInterfaceBodies(string source)
    {
        foreach (Match match in Regex.Matches(source, @"\bpublic\s+(?:partial\s+)?interface\s+(\w+)[^{;]*\{"))
        {
            var depth = 1;
            var index = match.Index + match.Length;
            var start = index;
            while (index < source.Length && depth > 0)
            {
                depth += source[index] == '{' ? 1 : source[index] == '}' ? -1 : 0;
                index++;
            }
            yield return (match.Groups[1].Value, source[start..index]);
        }
    }
}
