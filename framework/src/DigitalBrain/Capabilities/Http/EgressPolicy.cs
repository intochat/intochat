using System.Globalization;

namespace DigitalBrain.Capabilities.Http;

public enum EgressReach
{
    // Public addresses only.
    Public,
    // Public addresses, and loopback when the process runs on the person's own machine (EgressHost.LoopbackReachable).
    LoopbackAllowed,
    // Only the listed hosts, and only at their public addresses.
    FixedHosts,
}

// What a named outbound client may reach, declared once where the client is registered (Egress.AddEgressClient). Every policy
// follows no redirect, uses no proxy and vets each connection at connect time (VettedConnect), which also defeats DNS rebinding.
public sealed class EgressPolicy
{
    private EgressPolicy(EgressReach reach, IReadOnlyList<string> hosts)
    {
        Reach = reach;
        Hosts = hosts;
    }

    // The default, for an address a person or a model named.
    public static EgressPolicy Public { get; } = new(EgressReach.Public, []);

    // A local model server (Ollama, an OpenAI-compatible server) or the dev sandbox: loopback is reached only from a process on
    // the person's own machine, so a no-cloud install keeps working and a hosted one never reaches its own network.
    public static EgressPolicy LoopbackAllowed { get; } = new(EgressReach.LoopbackAllowed, []);

    public EgressReach Reach { get; }

    // For FixedHosts: exact host names in IDN (punycode) lower-case form; empty otherwise.
    public IReadOnlyList<string> Hosts { get; }

    // Exact host names only: no wildcard, so a policy never covers a registrable domain's every subdomain, and no IP literal.
    public static EgressPolicy FixedHosts(params string[] hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        if (hosts.Length == 0)
        {
            throw new ArgumentException("A fixed-hosts policy names at least one host.", nameof(hosts));
        }

        return new(EgressReach.FixedHosts, [.. hosts.Select(Exact).Distinct(StringComparer.Ordinal)]);
    }

    // Whether host (as connected to) is one of the fixed hosts. Exact only, by design: stricter than an allow-list's
    // HttpHosts.Covers, which also takes "*.example.org", so the two are not merged.
    public bool Lists(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var name = host.Trim('[', ']').TrimEnd('.');
        return Hosts.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static string Exact(string host)
    {
        var name = host?.Trim().TrimEnd('.') ?? string.Empty;
        if (name.Length == 0 || name.Contains('*', StringComparison.Ordinal) || System.Net.IPAddress.TryParse(name.Trim('[', ']'), out _)
            || name.Split('.').Length < 2 || name.Split('.').Any(label => label.Length == 0))
        {
            throw new ArgumentException($"A fixed host is one exact host name with at least two labels, never a wildcard or an address: '{host}'.", nameof(host));
        }

        try
        {
            return new IdnMapping().GetAscii(name).ToLowerInvariant();
        }
        catch (ArgumentException error)
        {
            throw new ArgumentException($"'{host}' is not a host name.", nameof(host), error);
        }
    }

    // Whether this policy reaches loopback on host.
    public bool ReachesLoopback(EgressHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Reach == EgressReach.LoopbackAllowed && host.LoopbackReachable;
    }

    public override string ToString() => Reach == EgressReach.FixedHosts ? $"FixedHosts({string.Join(", ", Hosts)})" : Reach.ToString();
}

// Where the process runs: on the person's own machine, where loopback is theirs, or hosted. The host says it once
// (Egress.AddEgressHost); when nothing is registered the process counts as hosted, so loopback is refused.
public sealed record EgressHost(bool LoopbackReachable)
{
    public static EgressHost Hosted { get; } = new(false);

    public static EgressHost OwnMachine { get; } = new(true);
}

// A named client and the policy it was declared with.
public sealed record EgressDeclaration(string Name, EgressPolicy Policy);
